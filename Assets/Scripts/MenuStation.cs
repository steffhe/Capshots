using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;

// The main menu's backdrop: a lunar station in Lunar Outpost's style (LunarOutpost: its palette,
// modelling detail and tiled deck texture), built in code round the menu model so the menu scene
// needn't change. The scene's town (its "Town Backdrop" and "Envirnoment" floor) is switched off and
// replaced with a tiled landing pad at the same height (with a collider, so the fighting bots of
// MenuBattle still find ground) with painted markings, a hazard band and lamp posts; banded habitat
// modules on plinths with window bays and roof equipment, a dome with an airlock, a tapered lattice
// mast with a panel antenna and a parabolic dish (its own "Dish" transform, which the lobby sweeps),
// solar arrays with cell grids, a parked lander in thermal foil, a tank skid and service equipment
// (SetDressing's service assets), kept clear of the bots' arena, on the generated lunar surface
// (MoonSurface). Static parts are merged into one mesh per primitive and tint for each zone, so the
// whole station costs a few dozen draw calls. The sky, sun and Earth are the Moon's
// (MapLook.ApplyMenuMoon), with the Earth hung above and right of the camera's view and a low sun
// raking across from the left. Beacons blink. Made by MenuScenery (and, reduced, by LobbyShowcase
// when the lobby has its own studio); purely local presentation.
public class MenuStation : SetDressing
{
    // The menu scene's town scenery, switched off
    private static readonly string[] TownRoots = { "Town Backdrop", "Envirnoment" };

    // Lunar Outpost's palette
    private static readonly Color Hull = new Color(0.78f, 0.82f, 0.86f);
    private static readonly Color Frame = new Color(0.37f, 0.44f, 0.52f);
    private static readonly Color Ink = new Color(0.14f, 0.19f, 0.25f);
    private static readonly Color Glass = new Color(0.22f, 0.35f, 0.46f);
    private static readonly Color Solar = new Color(0.13f, 0.23f, 0.38f);
    private static readonly Color SolarAlt = new Color(0.19f, 0.30f, 0.44f);
    private static readonly Color Thermal = new Color(0.67f, 0.52f, 0.34f);
    private static readonly Color Lamp = new Color(0.78f, 0.86f, 0.92f);
    private static readonly Color PaintWhite = new Color(0.71f, 0.76f, 0.81f);
    private static readonly Color Hazard = new Color(0.82f, 0.63f, 0.34f);
    private static readonly Color Deck = new Color(0.22f, 0.24f, 0.28f);
    private static readonly Color DeckLine = new Color(0.30f, 0.33f, 0.37f);
    private static readonly Color Window = new Color(0.45f, 0.75f, 0.90f);
    // The menu's own accents
    private static readonly Color Cyan = new Color(0.12f, 0.91f, 1f);
    private static readonly Color Violet = new Color(0.64f, 0.46f, 1f);
    private static readonly Color Amber = new Color(1f, 0.67f, 0.2f);
    private static readonly Color Red = new Color(1f, 0.25f, 0.2f);

    private Vector3 origin, forward, right;
    private readonly List<Renderer> nearEdgeLights = new List<Renderer>();
    private readonly Dictionary<(PrimitiveType, Color, bool, bool), List<Matrix4x4>> batches = new();
    private readonly List<Mesh> ownedMeshes = new();
    private readonly StaticGeometry yard = new();
    private static Material deckMaterial;
    private static Mesh dishMesh;

    // The near edge was outside the original menu framing. Wide squad shots can put an
    // amber beacon directly in the foreground; hide that row while the lobby owns the camera.
    internal void SetLobbyFraming(bool lobby)
    {
        foreach (Renderer renderer in nearEdgeLights)
            if (renderer != null) renderer.enabled = !lobby;
    }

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

    // Reuse the actual menu station's habitat, dome and communications mast in a compact
    // preview. No floor colliders, terrain, bots, global lighting or gameplay scene loads.
    internal static Transform CreateSquadBackdrop(Transform parent, int layer)
    {
        var station = new GameObject("Lunar station backdrop").AddComponent<MenuStation>();
        station.transform.SetParent(parent, false);
        station.origin = parent.position;
        station.forward = Vector3.forward;
        station.right = Vector3.right;
        station.BuildHabitat();
        station.BuildMast();
        station.BuildLander();
        station.BuildTanks();
        // A reduced bank of the main menu's solar panels
        for (int i = 0; i < 3; i++) station.SolarPanel(13f + i * 4.6f, 24f);
        station.Flush("Solar");
        station.transform.localScale = Vector3.one * .31f;
        station.transform.localPosition = new Vector3(-1.4f, -.35f, 0f);
        foreach (Transform child in station.GetComponentsInChildren<Transform>(true)) child.gameObject.layer = layer;
        foreach (Renderer renderer in station.GetComponentsInChildren<Renderer>(true))
        { renderer.shadowCastingMode = ShadowCastingMode.Off; renderer.receiveShadows = false; }
        return station.transform;
    }

    private void Build(Camera cam, Vector3 feet)
    {
        forward = cam.transform.forward;
        forward.y = 0f;
        forward = forward.sqrMagnitude > 0.001f ? forward.normalized : Vector3.forward;
        right = Vector3.Cross(Vector3.up, forward);
        origin = feet;
        transform.SetPositionAndRotation(origin, Quaternion.LookRotation(forward, Vector3.up));

        // Sun low from behind the camera's left, raking across the pad; the Earth above and right of
        // the view, over the station
        Vector3 sunTravel = right * 0.55f + forward * 0.7f + Vector3.down * 0.42f;
        Vector3 earth = cam.ViewportPointToRay(new Vector3(0.91f, 0.85f, 0f)).direction;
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

    private void OnDestroy()
    {
        yard.Release();
        foreach (Mesh mesh in ownedMeshes)
            if (mesh != null) Destroy(mesh);
    }

    // In the station's frame: x right of the camera's view, y up from the floor, z away from the camera
    private Vector3 Point(float x, float y, float z) => origin + right * x + Vector3.up * y + forward * z;
    private Vector3 Point(Vector3 p) => Point(p.x, p.y, p.z);

    private Transform Part(string name, PrimitiveType type, Vector3 at, Vector3 scale, Vector3 euler, Color color,
        bool lit = false, bool solid = false)
        => Part(name, type, Point(at), transform.rotation * Quaternion.Euler(euler), scale, color, lit, solid);

    // Static parts, in the station's frame, merged per zone by Flush
    private void Add(PrimitiveType type, Vector3 at, Vector3 size, Quaternion turn, Color color, bool lit = false, bool shadows = false)
    {
        var key = (type, color, lit, shadows);
        if (!batches.TryGetValue(key, out var list)) batches[key] = list = new List<Matrix4x4>();
        list.Add(Matrix4x4.TRS(Point(at), transform.rotation * turn, size));
    }

    private void Box(Vector3 at, Vector3 size, Color color, bool lit = false, bool shadows = false)
        => Add(PrimitiveType.Cube, at, size, Quaternion.identity, color, lit, shadows);

    private void Cylinder(Vector3 at, Vector3 size, Color color, Quaternion turn, bool shadows = false)
        => Add(PrimitiveType.Cylinder, at, size, turn, color, false, shadows);

    private void Beam(Vector3 a, Vector3 b, float width, Color color)
    {
        Vector3 delta = b - a;
        Add(PrimitiveType.Cube, (a + b) * 0.5f, new Vector3(width, delta.magnitude, width),
            Quaternion.FromToRotation(Vector3.up, delta), color);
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

    // One of SetDressing's service assets, standing at a point in the station's frame
    private void Service(ServiceAsset asset, Vector3 at, float yaw, float scale)
        => AddServiceAsset(yard, asset, at, Quaternion.Euler(0f, yaw, 0f), scale);

    // Lunar Outpost's tiled deck: the map generators' tile pattern, a tile every 2 m on the pad's top
    private static Material DeckMaterial(Material fallback)
    {
        if (deckMaterial != null) return deckMaterial;
        Shader shader = Shader.Find("Universal Render Pipeline/Simple Lit");
        if (shader == null) shader = Shader.Find("Universal Render Pipeline/Lit");
        if (shader == null) return fallback;
        deckMaterial = new Material(shader) { name = "Menu Deck" };
        deckMaterial.DisableKeyword("_EMISSION");
        if (deckMaterial.HasProperty("_BaseMap"))
        {
            deckMaterial.SetTexture("_BaseMap", OfficeMap.Pattern("tile"));
            deckMaterial.SetTextureScale("_BaseMap", new Vector2(23f, 22f));
        }
        if (deckMaterial.HasProperty("_Smoothness")) deckMaterial.SetFloat("_Smoothness", 0.15f);
        return ToonLook.Follow(deckMaterial, false);
    }

    // The landing pad the model and the bots stand on: a tiled slab with a trim rim, panel joints, a
    // painted landing circle, a hazard band, light strips along its edges, lamp posts at the far
    // corners and amber lights blinking in a chase along the near edge
    private void BuildPad()
    {
        Renderer pad = Part("Pad", PrimitiveType.Cube, new Vector3(0f, -0.2f, 12f), new Vector3(46f, 0.4f, 44f), Vector3.zero, Deck, solid: true)
            .GetComponent<Renderer>();
        pad.sharedMaterial = DeckMaterial(pad.sharedMaterial);
        foreach (int side in new[] { -1, 1 })
            Box(new Vector3(side * 23.12f, -0.21f, 12f), new Vector3(0.24f, 0.44f, 44.5f), Ink, shadows: true);
        foreach (float z in new[] { -10.12f, 34.12f })
            Box(new Vector3(0f, -0.21f, z), new Vector3(46.5f, 0.44f, 0.24f), Ink, shadows: true);
        for (int i = -3; i <= 3; i++)
            Box(new Vector3(i * 6.5f, 0.004f, 12f), new Vector3(0.06f, 0.01f, 44f), DeckLine);
        for (int i = -3; i <= 3; i++)
            Box(new Vector3(0f, 0.004f, 12f + i * 6.2f), new Vector3(46f, 0.01f, 0.06f), DeckLine);

        // Landing circle: a painted ring of dashes, radial ticks and a centre cross
        Vector3 circle = new Vector3(-4f, 0.012f, 13f);
        for (int i = 0; i < 32; i++)
        {
            Quaternion turn = Quaternion.Euler(0f, i * 360f / 32f, 0f);
            Add(PrimitiveType.Cube, circle + turn * new Vector3(0f, 0f, 4.4f), new Vector3(0.62f, 0.012f, 0.22f), turn, PaintWhite);
            if (i % 2 == 0)
                Add(PrimitiveType.Cube, circle + turn * new Vector3(0f, 0f, 3.55f), new Vector3(0.12f, 0.012f, 0.7f), turn, PaintWhite);
        }
        Box(circle, new Vector3(1.6f, 0.012f, 0.16f), PaintWhite);
        Box(circle, new Vector3(0.16f, 0.012f, 1.6f), PaintWhite);

        // Hazard band along the far edge
        for (int i = -11; i <= 11; i += 2)
            Box(new Vector3(i * 2f, 0.01f, 33.1f), new Vector3(1.4f, 0.012f, 0.55f), Hazard);

        foreach (int side in new[] { -1, 1 })
            Box(new Vector3(side * 22.8f, 0.03f, 12f), new Vector3(0.18f, 0.06f, 44f), side < 0 ? Cyan : Violet, lit: true);
        Box(new Vector3(0f, 0.03f, 33.8f), new Vector3(46f, 0.06f, 0.18f), Cyan, lit: true);

        // Lamp posts at the far corners, their heads leaning over the pad
        foreach (int side in new[] { -1, 1 })
        {
            Vector3 foot = new Vector3(side * 21.6f, 0f, 32.6f);
            Box(foot + Vector3.up * 0.15f, new Vector3(0.6f, 0.3f, 0.6f), Ink);
            Beam(foot, foot + Vector3.up * 4.4f, 0.14f, Frame);
            Beam(foot + Vector3.up * 4.4f, foot + new Vector3(-side * 0.9f, 4.55f, -0.3f), 0.1f, Frame);
            Box(foot + new Vector3(-side * 0.95f, 4.48f, -0.32f), new Vector3(0.55f, 0.1f, 0.32f), Lamp, lit: true);
        }
        Flush("Pad");

        for (int i = 0; i < 10; i++)
        {
            Transform light = Part("Edge Light", PrimitiveType.Cube, new Vector3(-20f + i * 4.4f, 0.08f, -9.6f), new Vector3(0.3f, 0.12f, 0.3f), Vector3.zero, Amber, lit: true);
            nearEdgeLights.Add(light.GetComponent<Renderer>());
            Blink(light, Amber, 2.4f, i * 0.12f);
        }
    }

    // Two banded habitat modules on plinths with window bays and roof equipment, joined by a tube to
    // a dome with an airlock, and a cooling rack beside them
    private void BuildHabitat()
    {
        Quaternion across = Quaternion.Euler(0f, 0f, 90f);
        foreach (float x in new[] { 3f, 15f })
        {
            Box(new Vector3(x, 0.35f, 40f), new Vector3(9.6f, 0.7f, 4.6f), Frame, shadows: true);
            foreach (float end in new[] { -3.2f, 3.2f })
                Box(new Vector3(x + end, 1.0f, 40f), new Vector3(1.1f, 1.3f, 3.4f), Ink);
            Cylinder(new Vector3(x, 2.4f, 40f), new Vector3(4.2f, 5f, 4.2f), Hull, across, true);
            foreach (float band in new[] { -4.3f, -1.9f, 1.9f, 4.3f })
                Cylinder(new Vector3(x + band, 2.4f, 40f), new Vector3(4.32f, 0.12f, 4.32f), Frame, across);
            foreach (float end in new[] { -5.05f, 5.05f })
                Cylinder(new Vector3(x + end, 2.4f, 40f), new Vector3(3.2f, 0.08f, 3.2f), Ink, across);
            // Window bays: dark frames round lit panes on the side facing the camera
            for (int i = -1; i <= 1; i++)
            {
                float px = x + i * 2.4f + (i == 0 ? 0f : 0.15f * i);
                Box(new Vector3(px, 2.9f, 37.93f), new Vector3(1.45f, 0.7f, 0.18f), Ink);
                Box(new Vector3(px, 2.9f, 37.83f), new Vector3(1.15f, 0.42f, 0.06f), Window, lit: true);
            }
            Box(new Vector3(x, 1.55f, 38.1f), new Vector3(7.6f, 0.1f, 0.12f), Frame);
            // Equipment tray and vents on the roof
            Box(new Vector3(x, 4.6f, 40f), new Vector3(5.6f, 0.3f, 2.2f), Frame, shadows: true);
            for (int i = -3; i <= 3; i++)
                Box(new Vector3(x + i * 0.75f, 4.82f, 40f), new Vector3(0.16f, 0.14f, 1.7f), Hull);
            Box(new Vector3(x + 2.2f, 5.05f, 40.4f), new Vector3(0.7f, 0.5f, 0.7f), Ink);
        }
        Cylinder(new Vector3(9f, 2.4f, 40f), new Vector3(1.8f, 1.2f, 1.8f), Frame, across);
        foreach (float x in new[] { 7.9f, 10.1f })
            Cylinder(new Vector3(x, 2.4f, 40f), new Vector3(2.05f, 0.12f, 2.05f), Ink, across);
        Cylinder(new Vector3(-5.2f, 2f, 40f), new Vector3(1.6f, 3.6f, 1.6f), Frame, across);
        foreach (float x in new[] { -2.4f, -8f })
            Cylinder(new Vector3(x, 2f, 40f), new Vector3(1.85f, 0.12f, 1.85f), Ink, across);

        // Pressure dome on a plinth, with a ring, an airlock vestibule and a lit door
        Cylinder(new Vector3(-15f, 0.3f, 42f), new Vector3(14.6f, 0.3f, 14.6f), Frame, Quaternion.identity, true);
        Add(PrimitiveType.Sphere, new Vector3(-15f, 0.6f, 42f), new Vector3(14f, 11f, 14f), Quaternion.identity, Hull, shadows: true);
        Cylinder(new Vector3(-15f, 1.2f, 42f), new Vector3(14.25f, 0.12f, 14.25f), Ink, Quaternion.identity);
        Cylinder(new Vector3(-15f, 3.4f, 42f), new Vector3(12.15f, 0.08f, 12.15f), Frame, Quaternion.identity);
        Box(new Vector3(-15f, 1.6f, 35.4f), new Vector3(3.6f, 3.2f, 2.2f), Hull, shadows: true);
        Box(new Vector3(-15f, 3.3f, 35.4f), new Vector3(3.8f, 0.2f, 2.4f), Frame);
        Box(new Vector3(-15f, 1.45f, 34.28f), new Vector3(2.5f, 2.9f, 0.06f), Ink);
        Box(new Vector3(-15f, 1.4f, 34.22f), new Vector3(2.1f, 2.6f, 0.05f), Violet, lit: true);
        Box(new Vector3(-13.65f, 2.95f, 34.22f), new Vector3(0.22f, 0.14f, 0.05f), Lamp, lit: true);
        Add(PrimitiveType.Cube, new Vector3(-15f, 4.0f, 36.42f), new Vector3(4f, 0.3f, 0.1f), Quaternion.Euler(45f, 0f, 0f), Window, lit: true);
        Flush("Habitat");

        Service(ServiceAsset.CoolingRack, new Vector3(-3.6f, 0f, 37f), 180f, 1.1f);
        Service(ServiceAsset.PowerSkid, new Vector3(22f, 0f, 40.5f), 180f, 1.1f);
        yard.Flush(this, "Habitat equipment");
    }

    // A tapered lattice mast on a plinth, with a panel antenna, a parabolic dish and a red beacon
    // blinking at the top
    private void BuildMast()
    {
        const float x = 24f, z = 30f, height = 15f, low = 0.6f;
        float Half(float y) => Mathf.Lerp(1.0f, 0.45f, (y - low) / (height - low));
        Box(new Vector3(x, 0.3f, z), new Vector3(3f, 0.6f, 3f), Frame, shadows: true);
        foreach (float dx in new[] { -1f, 1f })
        foreach (float dz in new[] { -1f, 1f })
            Beam(new Vector3(x + dx * Half(low), low, z + dz * Half(low)), new Vector3(x + dx * Half(height), height, z + dz * Half(height)), 0.16f, Frame);
        const int levels = 6;
        for (int i = 0; i < levels; i++)
        {
            float y0 = low + i * (height - low) / levels, y1 = y0 + (height - low) / levels;
            float a = Half(y0), c = Half(y1);
            foreach (int f in new[] { -1, 1 })
            {
                Beam(new Vector3(x - a, y0, z + f * a), new Vector3(x + c, y1, z + f * c), 0.07f, Frame);
                Beam(new Vector3(x + f * a, y0, z - a), new Vector3(x + f * c, y1, z + c), 0.07f, Frame);
                Beam(new Vector3(x - c, y1, z + f * c), new Vector3(x + c, y1, z + f * c), 0.08f, Ink);
                Beam(new Vector3(x + f * c, y1, z - c), new Vector3(x + f * c, y1, z + c), 0.08f, Ink);
            }
        }
        Box(new Vector3(x, height + 0.15f, z), new Vector3(1.6f, 0.3f, 1.6f), Hull);
        Beam(new Vector3(x, height + 0.3f, z), new Vector3(x, height + 1.4f, z), 0.06f, Frame);
        // Panel antenna facing the camera, on a short arm
        Quaternion panel = Quaternion.Euler(0f, 15f, 0f);
        Vector3 antenna = new Vector3(x + 0.3f, height - 4f, z - 1.25f);
        Beam(new Vector3(x, height - 4f, z - 0.5f), antenna + new Vector3(0f, 0f, 0.1f), 0.12f, Ink);
        Add(PrimitiveType.Cube, antenna, new Vector3(1.7f, 1.3f, 0.16f), panel, Hull);
        Add(PrimitiveType.Cube, antenna + panel * new Vector3(0f, 0f, -0.1f), new Vector3(1.45f, 1.05f, 0.06f), panel, Glass);
        Beam(new Vector3(x - 0.5f, height - 2.5f, z), new Vector3(x - 1.2f, height - 2.5f, z), 0.14f, Ink);
        Flush("Mast");
        BuildDish(new Vector3(x - 1.4f, height - 2.5f, z));
        Blink(Part("Mast Beacon", PrimitiveType.Sphere, new Vector3(x, height + 1.55f, z), Vector3.one * 0.4f, Vector3.zero, Red, lit: true), Red, 1.6f, 0f);
        Service(ServiceAsset.AvionicsCabinet, new Vector3(20.6f, 0f, 31f), 180f, 1f);
        yard.Flush(this, "Mast equipment");
    }

    // An open parabolic dish with its feed on three struts, all under one "Dish" pivot that turns
    // about the vertical (the lobby sweeps it slowly)
    private void BuildDish(Vector3 at)
    {
        const float radius = 1.7f, depth = 0.55f;
        var pivot = new GameObject("Dish").transform;
        pivot.SetParent(transform, false);
        pivot.SetPositionAndRotation(Point(at), transform.rotation * Quaternion.Euler(0f, -140f, 0f));
        if (dishMesh == null) dishMesh = ReflectorMesh("Menu Dish", radius, depth, 0.08f, 4, 24);
        Quaternion tilt = pivot.rotation * Quaternion.Euler(-35f, 0f, 0f);
        Vector3 bowl = pivot.position + tilt * new Vector3(0f, 0f, 0.3f);
        Vector3 focus = bowl + tilt * new Vector3(0f, 0f, radius * radius / (4f * depth));
        Transform reflector = Part("Dish Bowl", PrimitiveType.Cube, bowl, tilt, Vector3.one, Hull);
        reflector.GetComponent<MeshFilter>().sharedMesh = dishMesh;
        reflector.SetParent(pivot, true);
        Part("Dish Mount", PrimitiveType.Cylinder, pivot.position, tilt * Quaternion.Euler(90f, 0f, 0f), new Vector3(0.5f, 0.2f, 0.5f), Frame).SetParent(pivot, true);
        Part("Dish Feed", PrimitiveType.Cylinder, focus, tilt * Quaternion.Euler(90f, 0f, 0f), new Vector3(0.22f, 0.14f, 0.22f), Ink).SetParent(pivot, true);
        for (int i = 0; i < 3; i++)
        {
            float a = (90f + i * 120f) * Mathf.Deg2Rad;
            Vector3 rim = bowl + tilt * new Vector3(radius * 0.95f * Mathf.Cos(a), radius * 0.95f * Mathf.Sin(a), depth * 0.9f);
            Vector3 delta = focus - rim;
            Part("Dish Strut", PrimitiveType.Cube, (rim + focus) * 0.5f, Quaternion.FromToRotation(Vector3.up, delta),
                new Vector3(0.05f, delta.magnitude, 0.05f), Frame).SetParent(pivot, true);
        }
    }

    // A tilted solar panel with a grid of cells, a spar, a post and a foot
    private void SolarPanel(float x, float z)
    {
        Quaternion tilt = Quaternion.Euler(-28f, 0f, 0f);
        Vector3 c = new Vector3(x, 1.7f, z);
        Add(PrimitiveType.Cube, c, new Vector3(4.1f, 0.08f, 2.7f), tilt, Frame, shadows: true);
        for (int ix = 0; ix < 4; ix++)
        for (int iz = 0; iz < 3; iz++)
        {
            Vector3 cell = new Vector3(-2f + (ix + 0.5f), 0.05f, -1.3f + (iz + 0.5f) * 2.6f / 3f);
            Add(PrimitiveType.Cube, c + tilt * cell, new Vector3(0.94f, 0.03f, 2.6f / 3f - 0.06f), tilt,
                (ix + iz) % 3 == 0 ? SolarAlt : Solar);
        }
        Add(PrimitiveType.Cube, c + tilt * new Vector3(0f, 0.07f, 0f), new Vector3(4.1f, 0.03f, 0.08f), tilt, Hull);
        Beam(new Vector3(x, 0f, z + 0.2f), c, 0.14f, Frame);
        Box(new Vector3(x, 0.05f, z + 0.2f), new Vector3(1.1f, 0.1f, 0.5f), Ink);
    }

    // Rows of solar panels off to the sides
    private void BuildSolarArrays()
    {
        foreach (int side in new[] { -1, 1 })
        {
            for (int row = 0; row < 2; row++)
                for (int i = 0; i < 4; i++)
                    SolarPanel(side * (30f + i * 4.6f), 22f + row * 6f);
            Flush(side < 0 ? "Solar Left" : "Solar Right");
        }
    }

    // A parked lander in thermal foil on four splayed legs, off the near left corner of the pad
    private void BuildLander()
    {
        Vector3 at = new Vector3(-17f, 0f, 6f);
        Quaternion q = Quaternion.Euler(0f, 20f, 0f);
        Add(PrimitiveType.Cube, at + new Vector3(0f, 2.3f, 0f), new Vector3(3f, 1.7f, 3f), q, Thermal, shadows: true);
        Add(PrimitiveType.Cube, at + new Vector3(0f, 3.2f, 0f), new Vector3(3.15f, 0.12f, 3.15f), q, Frame);
        Add(PrimitiveType.Cube, at + new Vector3(0f, 1.42f, 0f), new Vector3(3.15f, 0.1f, 3.15f), q, Frame);
        Cylinder(at + new Vector3(0f, 3.85f, 0f), new Vector3(2.4f, 0.55f, 2.4f), Hull, Quaternion.identity, true);
        Add(PrimitiveType.Sphere, at + new Vector3(0f, 4.4f, 0f), new Vector3(2.4f, 0.9f, 2.4f), Quaternion.identity, Hull, shadows: true);
        Add(PrimitiveType.Cube, at + q * new Vector3(0f, 3.95f, -1.17f), new Vector3(1.1f, 0.32f, 0.1f), q, Window, lit: true);
        Cylinder(at + new Vector3(0f, 1.15f, 0f), new Vector3(1.3f, 0.3f, 1.3f), Ink, Quaternion.identity);
        foreach (int side in new[] { -1, 1 })
            Add(PrimitiveType.Capsule, at + q * new Vector3(side * 1.75f, 2.3f, 0f), new Vector3(0.7f, 0.65f, 0.7f), q, Hull);
        for (int i = 0; i < 4; i++)
        {
            float yaw = 20f + 45f + i * 90f;
            Vector3 dir = Quaternion.Euler(0f, yaw, 0f) * Vector3.forward;
            Vector3 hip = at + dir * 1.45f + Vector3.up * 1.75f;
            Vector3 foot = at + dir * 2.7f + Vector3.up * 0.1f;
            Beam(hip, foot, 0.18f, Hull);
            Beam(at + dir * 1.2f + Vector3.up * 1.45f, Vector3.Lerp(hip, foot, 0.65f), 0.09f, Frame);
            Cylinder(foot, new Vector3(0.75f, 0.05f, 0.75f), Frame, Quaternion.identity);
            Add(PrimitiveType.Cube, at + dir * 2.05f + Vector3.up * 3.0f, new Vector3(0.22f, 0.22f, 0.22f), Quaternion.Euler(0f, yaw, 0f), Ink);
        }
        Beam(at + new Vector3(0.4f, 4.7f, 0.3f), at + new Vector3(0.4f, 5.6f, 0.3f), 0.05f, Frame);
        Flush("Lander");
        Blink(Part("Lander Light", PrimitiveType.Sphere, at + new Vector3(0.4f, 5.7f, 0.3f), Vector3.one * 0.22f, Vector3.zero, Amber, lit: true), Amber, 2f, 0.5f);
    }

    // A tank skid with two banded pressure tanks piped to a manifold, and a cargo pod, by the near
    // right of the pad
    private void BuildTanks()
    {
        Box(new Vector3(13.9f, 0.15f, 2.6f), new Vector3(4.4f, 0.3f, 3.6f), Frame, shadows: true);
        foreach (float side in new[] { -1f, 1f })
            Box(new Vector3(13.9f + side * 1.9f, 0.08f, 2.6f), new Vector3(0.4f, 0.16f, 3.8f), Ink);
        Vector3 manifold = new Vector3(13.9f, 2.9f, 2.6f);
        foreach (Vector3 tank in new[] { new Vector3(13f, 1.4f, 2f), new Vector3(14.8f, 1.4f, 3.2f) })
        {
            Add(PrimitiveType.Capsule, tank, new Vector3(1.4f, 1.1f, 1.4f), Quaternion.identity, Hull, shadows: true);
            foreach (float y in new[] { -0.45f, 0.45f })
                Cylinder(tank + Vector3.up * y, new Vector3(1.46f, 0.06f, 1.46f), Frame, Quaternion.identity);
            Add(PrimitiveType.Cylinder, tank, new Vector3(1.46f, 0.05f, 1.46f), Quaternion.identity, Amber, lit: true);
            Beam(tank + Vector3.up * 1.0f, manifold, 0.1f, Frame);
        }
        Box(manifold, new Vector3(0.3f, 0.3f, 0.3f), Ink);
        Box(new Vector3(12.2f, 0.55f, 2.6f), new Vector3(0.05f, 0.3f, 0.5f), Glass);
        Flush("Tanks");
        Service(ServiceAsset.CargoPod, new Vector3(12.2f, 0f, 5.6f), -12f, 0.7f);
        yard.Flush(this, "Tank yard");
    }
}
