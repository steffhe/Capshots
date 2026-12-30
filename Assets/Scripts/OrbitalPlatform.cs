using System.Collections.Generic;
using UnityEngine;
using UnityEngine.SceneManagement;

// Orbit's platform, built by MapLook when the map loads (its "orbit" look): the arena
// becomes a deck in space. The arena is the rectangle of the map's see-through boundary walls
// (BoundaryField). The huge ground plane under the map is cropped to the platform (a few metres past
// the walls), keeping its material and baked lightmap; its collider is left whole, so walking and the
// bots' navmesh are unchanged. Every other renderer entirely outside the walls (the grass and props
// that stood round the old field) is switched off. Round the deck: the platform's hull underneath with
// a segmented service bus, rim lights, articulated truss arms with photovoltaic blankets, radiator panels, a docking arm with a parked
// service vehicle, antenna masts with blinking beacons and slowly turning telemetry dishes, a big parabolic antenna on a boom that slowly sweeps the sky, the underside
// wrapped in gold foil. Inside, the arena itself is restyled as a satellite (RestyleArena): its
// renderers use scene-local material copies, replacing the placeholder grid on cargo and command
// panels; the deck, walls and cargo then go on the maps' surface shader
// (SurfaceArena). MapLook builds scenery only.
// Manager installs the separate solid maintenance routes (and the centre jump pad) on every peer before
// navigation. The Moon and the distant ring station in the sky are in OrbitalPlatform.Views.cs; the
// central command structure's jump pad and visual pass are in OrbitalPlatform.Centre.cs; the deck's
// floor detail, contact plates, hull wall and crate detail, cable trays and distant satellites in
// OrbitalPlatform.Detail.cs.
public partial class OrbitalPlatform : SetDressing
{
    // How far the deck reaches past the boundary walls
    private const float Margin = 5f;

    private static readonly Color Hull = new Color(0.76f, 0.80f, 0.85f);
    private static readonly Color HullDark = new Color(0.19f, 0.25f, 0.32f);
    private static readonly Color Solar = new Color(0.12f, 0.22f, 0.38f);
    private static readonly Color SolarAlternate = new Color(0.17f, 0.29f, 0.46f);
    private static readonly Color Frame = new Color(0.45f, 0.53f, 0.62f);
    private static readonly Color WorkLight = new Color(0.76f, 0.86f, 0.93f);
    private static readonly Color Cyan = new Color(0.36f, 0.64f, 0.80f);
    private static readonly Color Amber = new Color(0.79f, 0.57f, 0.32f);
    private static readonly Color Red = new Color(1f, 0.25f, 0.2f);

    // The platform: the arena's rectangle plus the margin (x and z), and the deck's height
    private Rect deck;
    private float floor;
    private readonly List<Mesh> ownedMeshes = new List<Mesh>();
    private readonly StaticGeometry serviceAssets = new StaticGeometry();

    // Called before navigation collection, independently of the cosmetic sky setup.
    // Map 2's StarterAssets floor is at world y = 0. Keep unit world transforms
    // under Map so the minimap and bot bake both see the same boxes as the player.
    public static void InstallRoutes(Scene scene)
    {
        if (scene.name != "Map 2") return;
        foreach (GameObject root in scene.GetRootGameObjects())
        {
            if (root.name != "Map") continue;
            if (root.transform.Find("Maintenance") != null) return;
            GameObject routes = new GameObject("Maintenance");
            SceneManager.MoveGameObjectToScene(routes, scene);
            routes.transform.SetParent(root.transform, true);
            routes.AddComponent<OrbitalPlatform>().BuildMaintenance();
            return;
        }
    }

    private const float PortTransfer = -26.8f, StarboardTransfer = 43.1f;
    private const float TransferMid = 24.5f, TransferGap = 6.1f, TransferLength = 6.4f, TransferTread = .42f;
    private const int TransferRises = 15;

    private void BuildMaintenance()
    {
        const float mid = TransferMid, halfGap = TransferGap, length = TransferLength, width = 3.4f;
        const int rises = TransferRises;
        var guideLights = new List<Matrix4x4>();
        const float rise = .2f, tread = TransferTread, height = rises * rise;
        int ground = LayerMask.NameToLayer("Ground");

        void Panel(Vector3 at, Vector3 size, Color tint, float yaw = 0f)
            => serviceAssets.Add(PrimitiveType.Cube, tint, Matrix4x4.TRS(at, Quaternion.Euler(0f, yaw, 0f), size));

        void Solid(string label, Vector3 at, Vector3 size, Color tint)
        {
            var part = new GameObject(label) { layer = ground };
            part.transform.SetParent(transform, false);
            part.transform.localPosition = at;
            part.AddComponent<BoxCollider>().size = size;
            Panel(at, size, tint);
        }

        // The raised strip crosses the ground lane at right angles. Keep both
        // sides open below it so a missed jump never strands a pilot.
        foreach (float x in new[] { PortTransfer, StarboardTransfer })
        foreach (int sign in new[] { -1, 1 })
        {
            Vector3 P(float offset, float y, float back) => new Vector3(x + offset, y, mid + sign * (halfGap + back));
            Color lane = x < 0f ? Cyan : Amber;
            Solid("Transfer deck", P(0f, height - .18f, length / 2f), new Vector3(width, .36f, length), HullDark);
            for (int i = 1; i < rises; i++)
            {
                float top = i * rise;
                float back = length + (rises - i - .5f) * tread;
                Solid("Service stair", P(0f, top / 2f, back), new Vector3(width, top, tread), Frame);
                if (i % 3 != 1) continue;
                Panel(P(0f, top + .009f, back + .15f), new Vector3(width - .18f, .012f, .08f), lane);
                // Flush marker pairs on the approach side of the riser, below the tread.
                for (int edge = -1; edge <= 1; edge += 2)
                {
                    Panel(P(edge * 1.34f, top - .1f, back + tread * .5f), new Vector3(.52f, .15f, .024f), HullDark);
                    AddBox(guideLights, P(edge * 1.34f, top - .1f, back + tread * .5f + .016f),
                        Quaternion.identity, new Vector3(.39f, .065f, .018f));
                }
            }
            foreach (int side in new[] { -1, 1 })
            {
                Solid("Dock support", P(side * 1.48f, 1.32f, .32f), new Vector3(.4f, 2.64f, .52f), Frame);
                Panel(P(side * 1.48f, 1.92f, .32f), new Vector3(.42f, .38f, .54f), lane);
                Panel(P(side * 1.57f, height + .012f, length / 2f), new Vector3(.09f, .016f, length - .12f), lane);
                for (int i = 0; i < 2; i++)
                    Panel(P(side * .36f, height + .012f, 1.16f + i * .78f),
                        new Vector3(.85f, .016f, .16f), Hull, -sign * side * 32f);
            }
            // Bracket the landing. One broad bar to port, two narrow bars to starboard.
            for (int edge = -1; edge <= 1; edge += 2)
            {
                Panel(P(edge * 1.18f, height + .012f, 3.72f), new Vector3(.12f, .016f, 1.42f), lane);
                Panel(P(edge * .91f, height + .012f, 4.49f), new Vector3(.66f, .016f, .12f), lane);
            }
            int marks = x < 0f ? 1 : 2;
            for (int mark = 0; mark < marks; mark++)
                Panel(P((mark - (marks - 1) * .5f) * .36f, height + .012f, 3.72f),
                    new Vector3(marks == 1 ? .34f : .18f, .016f, .94f), Hull);
            AddBox(guideLights, P(0f, height - .37f, 2.7f), Quaternion.identity, new Vector3(1.8f, .024f, .14f));
            Panel(P(0f, height + .012f, .45f), new Vector3(2.85f, .016f, .14f), Amber);
            Panel(P(0f, height - .18f, -.012f), new Vector3(2.84f, .12f, .02f), lane);
        }

        // Staggered power cabinets screen entries to the central structure.
        // The short axis faces the approach, leaving the long perimeter lanes open.
        void Cabinet(float x, float z, bool across, float h)
        {
            Vector3 Size(float w, float y, float d) => across ? new Vector3(w, y, d) : new Vector3(d, y, w);
            Vector3 P(float u, float y, float v) => new Vector3(x, y, z) + Size(u, 0f, v);
            Solid("Power cabinet", P(0f, h / 2f, 0f), Size(3.6f, h, 1.24f), Hull);
            foreach (int side in new[] { -1, 1 })
            {
                Panel(P(side * 1.56f, h / 2f, 0f), Size(.18f, h + .02f, 1.26f), Frame);
                Panel(P(0f, h * .54f, side * .626f), Size(2.7f, h * .56f, .018f), HullDark);
                for (int i = 0; i < 6; i++)
                    Panel(P(-1.1f + i * .26f, h * .54f, side * .642f), Size(.11f, h * .36f, .018f), Frame);
                Panel(P(.92f, h * .66f, side * .642f), Size(.55f, .09f, .018f), Amber);
            }
        }
        Cabinet(-10f, 22.5f, false, 1.55f);
        Cabinet(-2f, 13f, true, 1.25f);
        Cabinet(10f, 39f, true, 1.25f);
        Cabinet(34f, 26f, false, 1.55f);
        BuildCentrePad(ground);
        serviceAssets.Flush(this, "Maintenance hardware");
        Renderer guides = Merged("Transfer stair and underpass lights", PrimitiveType.Cube, guideLights, WorkLight, true);
        ownedMeshes.Add(guides.GetComponent<MeshFilter>().sharedMesh);
    }

    public static void Build(Scene scene)
    {
        Physics.SyncTransforms();
        if (!ArenaRect(scene, out Rect arena, out float wallBase))
        {
            Debug.LogWarning("OrbitalPlatform: no boundary walls found; only the sky changes");
            return;
        }
        Rect platform = new Rect(arena.xMin - Margin, arena.yMin - Margin, arena.width + Margin * 2f, arena.height + Margin * 2f);

        // The ground plane(s) reaching far past the walls: cropped to the platform
        List<MeshRenderer> grounds = new List<MeshRenderer>();
        float floor = wallBase;
        foreach (GameObject root in scene.GetRootGameObjects())
        {
            foreach (MeshRenderer r in root.GetComponentsInChildren<MeshRenderer>())
            {
                Bounds b = r.bounds;
                if (b.size.x < arena.width * 1.5f || b.size.z < arena.height * 1.5f || b.size.y > 2f) continue;
                grounds.Add(r);
                floor = b.max.y;
            }
        }

        OrbitalPlatform built = new GameObject("Orbital Platform").AddComponent<OrbitalPlatform>();
        SceneManager.MoveGameObjectToScene(built.gameObject, scene);
        built.deck = platform;
        built.floor = floor;

        foreach (MeshRenderer ground in grounds)
        {
            if (!CropGround(ground, platform))
            {
                // Can't be cropped (unreadable or batched): hidden, with a plain deck in its place
                ground.enabled = false;
                built.Part("Deck", PrimitiveType.Cube, new Vector3(platform.center.x, floor - 0.05f, platform.center.y), Quaternion.identity,
                    new Vector3(platform.width, 0.1f, platform.height), new Color(0.42f, 0.45f, 0.49f));
                Debug.LogWarning($"OrbitalPlatform: couldn't crop {ground.name}; drew a plain deck instead");
            }
        }
        HideOutside(scene, arena, grounds, built.transform);
        built.RestyleArena(scene, arena, grounds);
        built.Dress();
        built.SurfaceArena();
    }

    private const float OrbitFieldFarVisibility = .03f;

    // The boundary walls' rectangle (x, z) and the height of their foot
    private static bool ArenaRect(Scene scene, out Rect rect, out float wallBase)
    {
        rect = default;
        wallBase = 0f;
        BoundaryField field = null;
        foreach (GameObject root in scene.GetRootGameObjects())
        {
            field = root.GetComponentInChildren<BoundaryField>(true);
            if (field != null) break;
        }
        if (field == null) return false;
        // Against black space the field's far grid reads as lines across the stars and the Earth;
        // the deck's lit edge (BoundaryEdge) already shows the boundary from afar. Set before its Start.
        field.farVisibility = Mathf.Min(field.farVisibility, OrbitFieldFarVisibility);
        BoxCollider[] walls = field.walls != null && field.walls.Length > 0 ? field.walls : field.GetComponentsInChildren<BoxCollider>(true);
        bool any = false;
        Bounds all = default;
        foreach (BoxCollider wall in walls)
        {
            if (wall == null || !wall.enabled || !wall.gameObject.activeInHierarchy) continue;
            if (!any) all = wall.bounds;
            else all.Encapsulate(wall.bounds);
            any = true;
        }
        if (!any) return false;
        rect = new Rect(all.min.x, all.min.z, all.size.x, all.size.z);
        wallBase = all.min.y;
        return true;
    }

    // Replaces a flat ground mesh with one covering only the platform, its UVs (and lightmap UVs)
    // carried over by fitting the original's planar mapping, so the texture and bake line up
    private static bool CropGround(MeshRenderer renderer, Rect platform)
    {
        MeshFilter filter = renderer.GetComponent<MeshFilter>();
        Mesh source = filter != null ? filter.sharedMesh : null;
        if (source == null || !source.isReadable || renderer.isPartOfStaticBatch) return false;

        // Worked out in world space: the mesh's own axes may be rotated (a Z-up FBX)
        Transform t = renderer.transform;
        Vector3[] vertices = source.vertices;
        if (vertices.Length < 3) return false;
        Vector3[] world = new Vector3[vertices.Length];
        float y = 0f;
        for (int i = 0; i < vertices.Length; i++)
        {
            world[i] = t.TransformPoint(vertices[i]);
            y += world[i].y;
        }
        y /= vertices.Length;
        List<Vector2> uv0 = new List<Vector2>(), uv1 = new List<Vector2>();
        source.GetUVs(0, uv0);
        source.GetUVs(1, uv1);
        bool hasUv0 = uv0.Count == vertices.Length, hasUv1 = uv1.Count == vertices.Length;
        if (!PlanarFit(world, uv0, hasUv0, out Vector3 u0, out Vector3 v0) | !PlanarFit(world, uv1, hasUv1, out Vector3 u1, out Vector3 v1))
            if (hasUv0 || hasUv1) return false;

        // The source's own (local) normal, so the deck is lit and reflects as the ground was
        Vector3 normal = Vector3.zero;
        foreach (Vector3 sourceNormal in source.normals) normal += sourceNormal;
        normal = normal.sqrMagnitude > 1e-6f ? normal.normalized : t.InverseTransformDirection(Vector3.up).normalized;

        const int cells = 16;
        int columns = cells + 1;
        Vector3[] points = new Vector3[columns * columns];
        Vector2[] uvA = hasUv0 ? new Vector2[points.Length] : null, uvB = hasUv1 ? new Vector2[points.Length] : null;
        Vector3[] normals = new Vector3[points.Length];
        for (int j = 0; j <= cells; j++)
        {
            for (int i = 0; i <= cells; i++)
            {
                int k = j * columns + i;
                float x = Mathf.Lerp(platform.xMin, platform.xMax, i / (float)cells), z = Mathf.Lerp(platform.yMin, platform.yMax, j / (float)cells);
                points[k] = t.InverseTransformPoint(new Vector3(x, y, z));
                normals[k] = normal;
                if (hasUv0) uvA[k] = new Vector2(u0.x * x + u0.y * z + u0.z, v0.x * x + v0.y * z + v0.z);
                if (hasUv1) uvB[k] = new Vector2(u1.x * x + u1.y * z + u1.z, v1.x * x + v1.y * z + v1.z);
            }
        }
        int[] triangles = new int[cells * cells * 6];
        int n = 0;
        for (int j = 0; j < cells; j++)
        {
            for (int i = 0; i < cells; i++)
            {
                int a = j * columns + i, b = a + 1, c = a + columns, d = c + 1;
                triangles[n++] = a; triangles[n++] = c; triangles[n++] = b;
                triangles[n++] = b; triangles[n++] = c; triangles[n++] = d;
            }
        }

        Mesh cropped = new Mesh { name = source.name + " (platform)", vertices = points, normals = normals, triangles = triangles };
        if (hasUv0) cropped.uv = uvA;
        if (hasUv1) cropped.uv2 = uvB;
        if (source.tangents != null && source.tangents.Length > 0) cropped.RecalculateTangents();
        cropped.RecalculateBounds();
        filter.sharedMesh = cropped;
        return true;
    }

    // Least-squares fit of a planar mapping uv = (a x + b z + c) from the vertices' world positions
    private static bool PlanarFit(Vector3[] vertices, List<Vector2> uvs, bool has, out Vector3 u, out Vector3 v)
    {
        u = v = Vector3.zero;
        if (!has) return true;
        double sxx = 0, sxz = 0, szz = 0, sx = 0, sz = 0, count = vertices.Length;
        double sxu = 0, szu = 0, su = 0, sxv = 0, szv = 0, sv = 0;
        for (int i = 0; i < vertices.Length; i++)
        {
            double x = vertices[i].x, z = vertices[i].z;
            sxx += x * x; sxz += x * z; szz += z * z; sx += x; sz += z;
            sxu += x * uvs[i].x; szu += z * uvs[i].x; su += uvs[i].x;
            sxv += x * uvs[i].y; szv += z * uvs[i].y; sv += uvs[i].y;
        }
        double[,] m = { { sxx, sxz, sx }, { sxz, szz, sz }, { sx, sz, count } };
        if (!Solve(m, sxu, szu, su, out u)) return false;
        return Solve(m, sxv, szv, sv, out v);
    }

    // Cramer's rule for the 3x3 normal equations
    private static bool Solve(double[,] m, double r0, double r1, double r2, out Vector3 result)
    {
        result = Vector3.zero;
        double det = Det(m[0, 0], m[0, 1], m[0, 2], m[1, 0], m[1, 1], m[1, 2], m[2, 0], m[2, 1], m[2, 2]);
        if (System.Math.Abs(det) < 1e-9) return false;
        double a = Det(r0, m[0, 1], m[0, 2], r1, m[1, 1], m[1, 2], r2, m[2, 1], m[2, 2]) / det;
        double b = Det(m[0, 0], r0, m[0, 2], m[1, 0], r1, m[1, 2], m[2, 0], r2, m[2, 2]) / det;
        double c = Det(m[0, 0], m[0, 1], r0, m[1, 0], m[1, 1], r1, m[2, 0], m[2, 1], r2) / det;
        result = new Vector3((float)a, (float)b, (float)c);
        return true;
    }

    private static double Det(double a, double b, double c, double d, double e, double f, double g, double h, double i)
        => a * (e * i - f * h) - b * (d * i - f * g) + c * (d * h - e * g);

    // Switches off every renderer wholly outside the walls: there's only space out there now. The
    // Manager's objects (HUD, map camera) and the platform's own pieces are left alone.
    private static void HideOutside(Scene scene, Rect arena, List<MeshRenderer> grounds, Transform platform)
    {
        Rect keep = new Rect(arena.xMin - 1f, arena.yMin - 1f, arena.width + 2f, arena.height + 2f);
        foreach (GameObject root in scene.GetRootGameObjects())
        {
            if (root.transform == platform || root.GetComponentInChildren<Manager>(true) != null) continue;
            foreach (Renderer r in root.GetComponentsInChildren<Renderer>())
            {
                if (r is MeshRenderer mesh && grounds.Contains(mesh)) continue;
                Bounds b = r.bounds;
                bool outside = b.max.x < keep.xMin || b.min.x > keep.xMax || b.max.z < keep.yMin || b.min.z > keep.yMax;
                if (outside) r.enabled = false;
            }
        }
    }

    // In world space: x and z across the deck, y from the deck's surface
    private Vector3 At(float x, float y, float z) => new Vector3(x, floor + y, z);

    private Transform Box(string name, Vector3 at, Vector3 size, Color color, float yaw = 0f, float tilt = 0f, bool lit = false)
        => Part(name, PrimitiveType.Cube, at, Quaternion.Euler(tilt, yaw, 0f), size, color, lit);

    private void Dress()
    {
        BuildHull();
        BuildRim();
        BuildSolarWings();
        BuildRadiators();
        BuildDock();
        BuildMasts();
        BuildDeckServices();
        BuildDish();
        BuildSpaceViews();
        BuildCentreDetail();
        BuildDeckDetail();
    }

    // Purpose-built service equipment on the non-playable outer deck, not in firing lanes.
    private void BuildDeckServices()
    {
        if (deck.width < 20f || deck.height < 20f) return;
        for (int side = -1; side <= 1; side += 2)
        {
            float x = side < 0 ? deck.xMin + 2.4f : deck.xMax - 2.4f;
            Quaternion facing = Quaternion.Euler(0f, side < 0 ? 90f : -90f, 0f);
            AddServiceAsset(serviceAssets, ServiceAsset.AvionicsCabinet, At(x, 0.02f, deck.center.y - 4f), facing, 0.9f);
            AddServiceAsset(serviceAssets, ServiceAsset.CoolingRack, At(x, 0.02f, deck.center.y + 1f), facing, 0.85f);
            AddServiceAsset(serviceAssets, ServiceAsset.CargoPod, At(x, 0.02f, deck.center.y + 6f), facing, 0.8f);
            BuildDockStations(x, side);
            serviceAssets.Flush(this, "Orbital service strip " + side);
        }
    }

    // Small power and docking stations opposite the transfer decks. Only the
    // guide lamps change over time, using the shared reduced-motion beacon path.
    private void BuildDockStations(float x, int side)
    {
        foreach (int end in new[] { -1, 1 })
        {
            float z = deck.center.y + end * 13f;
            void Piece(Color tint, float u, float y, float v, Vector3 size, float tilt = 0f)
            {
                serviceAssets.Add(PrimitiveType.Cube, tint, Matrix4x4.TRS(At(x + side * u, y, z + v),
                    Quaternion.Euler(0f, 0f, side * tilt), size));
            }
            Piece(HullDark, 0f, .35f, 0f, new Vector3(2.2f, .7f, 2.8f));
            Piece(Hull, 0f, 1.65f, 0f, new Vector3(.9f, 1.9f, 1.1f));
            Piece(Frame, 0f, 2.68f, 0f, new Vector3(.5f, .26f, 5.4f));
            foreach (int wing in new[] { -1, 1 })
            {
                float offset = wing * 1.75f;
                Piece(Frame, 0f, 2.92f, offset, new Vector3(2.6f, .12f, 2.5f), 32f);
                for (int i = -2; i <= 2; i++)
                for (int j = -2; j <= 2; j++)
                    Piece((i + j) % 2 == 0 ? Solar : SolarAlternate,
                        i * .42f - .053f, 3.005f + i * .262f, offset + j * .47f,
                        new Vector3(.46f, .05f, .43f), 32f);
                Piece(Amber, -.64f, 1.38f, wing * .84f, new Vector3(.42f, 1.4f, .26f));
                Piece(Frame, -.93f, 2f, wing * .84f, new Vector3(.74f, .24f, .32f));
            }
            Color signal = side < 0 ? Cyan : Amber;
            Blink(Box("Dock approach lamp", At(x - side * .52f, 2.14f, z), new Vector3(.18f, .22f, .82f),
                signal, lit: true), signal, 2.8f, end < 0 ? 0f : .5f);

            // Lit maintenance chevrons on the deck in front of the station, pointing at it
            var chevrons = new List<Matrix4x4>();
            for (int k = 0; k < 3; k++)
            {
                float u = -side * (1.5f + k * .45f);
                foreach (int arm in new[] { -1, 1 })
                    AddBox(chevrons, At(x + u, .035f, z + arm * .24f), Quaternion.Euler(0f, arm * side * 35f, 0f), new Vector3(.12f, .02f, .62f));
            }
            Blink(Merged("Dock maintenance chevrons", PrimitiveType.Cube, chevrons, signal, true).transform, signal, 2.8f, end < 0 ? .25f : .75f);
        }
    }

    // A big parabolic antenna on a boom off the near side, turned up towards the sky, with its feed
    // horn on struts
    private void BuildDish()
    {
        Vector2 c = deck.center;
        Vector3 root = At(c.x - deck.width * 0.25f, -1.5f, deck.yMin);
        Vector3 hub = root + new Vector3(-4f, 10f, -17f);
        Beam("Dish Boom", root, hub, 1.1f, HullDark);
        Part("Dish Gimbal", PrimitiveType.Sphere, hub, Quaternion.identity, Vector3.one * 2.4f, Frame);
        int head = transform.childCount;
        Quaternion facing = Quaternion.LookRotation(new Vector3(-0.3f, 0.65f, -0.7f).normalized);
        const float radius = 8f, depth = 2.4f;
        BuildReflector("High Gain Reflector", hub, facing, radius, depth);
        Vector3 feed = hub + facing * new Vector3(0f, 0f, radius * radius / (4f * depth));
        Part("Feed Horn", PrimitiveType.Cylinder, feed, facing * Quaternion.Euler(90f, 0f, 0f), new Vector3(1.2f, 0.65f, 1.2f), Hull);
        for (int i = 0; i < 3; i++)
        {
            float a = i * Mathf.PI * 2f / 3f;
            Vector3 foot = hub + facing * new Vector3(Mathf.Cos(a) * radius, Mathf.Sin(a) * radius, depth);
            Beam("Feed Strut", foot, feed, 0.16f, HullDark);
        }
        Blink(Part("Feed Light", PrimitiveType.Sphere, feed + facing * new Vector3(0f, 0f, 0.8f), Quaternion.identity, Vector3.one * 0.35f, Red, lit: true), Red, 2f, 0.7f);
        // The dish slowly sweeps the sky on its gimbal
        Gather("High Gain Antenna Head", hub, head).gameObject.AddComponent<Sweep>();
    }

    // Moves the parts built since child 'from' under a new pivot at 'pivot', so they can turn together
    private Transform Gather(string name, Vector3 pivot, int from)
    {
        Transform head = new GameObject(name).transform;
        head.SetParent(transform, false);
        head.position = pivot;
        while (transform.childCount > from + 1 && transform.GetChild(from) != head) transform.GetChild(from).SetParent(head, true);
        return head;
    }

    // A genuine open parabolic bowl, with separate front/back vertices and normals so it reads
    // correctly from either side. The feed sits at the focus rather than inside a solid disc.
    private void BuildReflector(string name, Vector3 center, Quaternion rotation, float radius, float depth)
    {
        const int rings = 6, sides = 32;
        Mesh mesh = ReflectorMesh(name, radius, depth, 0.12f, rings, sides);
        ownedMeshes.Add(mesh);
        Transform part = Part(name, PrimitiveType.Cube, center, rotation, Vector3.one, Hull);
        part.GetComponent<MeshFilter>().sharedMesh = mesh;

        var rim = new List<Matrix4x4>();
        for (int i = 0; i < sides; i++)
        {
            float a = i * Mathf.PI * 2f / sides, b = (i + 1) * Mathf.PI * 2f / sides;
            Vector3 from = center + rotation * new Vector3(radius * Mathf.Cos(a), radius * Mathf.Sin(a), depth - 0.06f);
            Vector3 to = center + rotation * new Vector3(radius * Mathf.Cos(b), radius * Mathf.Sin(b), depth - 0.06f);
            AddBeam(rim, from, to, 0.19f);
        }
        Merged(name + " Rim", PrimitiveType.Cube, rim, Frame, false);
    }

    private void OnDestroy()
    {
        serviceAssets.Release();
        foreach (Mesh mesh in ownedMeshes)
            if (mesh != null) Destroy(mesh);
        ReleaseDeckDetail();
        foreach (Material copy in restyled.Values)
            if (copy != null) Destroy(copy);
        restyled.Clear();
        foreach (Material made in surfaces.Values)
            if (made != null) Destroy(made);
        surfaces.Clear();
    }

    private void Beam(string name, Vector3 from, Vector3 to, float width, Color color)
    {
        Vector3 delta = to - from;
        Part(name, PrimitiveType.Cylinder, (from + to) * 0.5f, Quaternion.FromToRotation(Vector3.up, delta),
            new Vector3(width, delta.magnitude * 0.5f, width), color);
    }

    private static void AddBeam(List<Matrix4x4> batch, Vector3 from, Vector3 to, float width)
    {
        Vector3 delta = to - from;
        batch.Add(Matrix4x4.TRS((from + to) * 0.5f, Quaternion.FromToRotation(Vector3.up, delta),
            new Vector3(width, delta.magnitude, width)));
    }

    private static void AddBox(List<Matrix4x4> batch, Vector3 position, Quaternion rotation, Vector3 size)
        => batch.Add(Matrix4x4.TRS(position, rotation, size));

    #region Gold foil and the arena's restyle

    private static Material foil;
    private static readonly Color FoilGold = new Color(0.69f, 0.53f, 0.29f);

    // Satellite insulation: crinkled-looking gold metal (lit, shiny, a little rough)
    private static Material FoilMaterial
    {
        get
        {
            if (foil != null) return foil;
            Shader lit = Shader.Find("Universal Render Pipeline/Lit");
            foil = new Material(lit) { name = "Gold Foil" };
            foil.SetColor("_BaseColor", FoilGold);
            foil.SetFloat("_Metallic", 0.85f);
            foil.SetFloat("_Smoothness", 0.62f);
            return ToonLook.Follow(foil, false);
        }
    }

    private Transform Foil(Transform part)
    {
        Renderer r = part.GetComponent<Renderer>();
        r.sharedMaterial = FoilMaterial;
        Paint(r, FoilGold, 0f);
        return part;
    }

    // Per-map finishes. A material can be used both on the floor and on imported equipment.
    private readonly Dictionary<(Material source, string variant), Material> restyled = new();
    private static readonly Color DeckSteel = new Color(0.36f, 0.43f, 0.51f);
    private static readonly Color HullPanel = new Color(0.82f, 0.85f, 0.89f);

    private void RestyleArena(Scene scene, Rect arena, List<MeshRenderer> grounds)
    {
        int crate = 0;
        foreach (GameObject root in scene.GetRootGameObjects())
        {
            if (root.transform == transform || root.GetComponentInChildren<Manager>(true) != null) continue;
            foreach (MeshRenderer r in root.GetComponentsInChildren<MeshRenderer>())
            {
                if (!r.enabled) continue;
                Material[] materials = r.sharedMaterials;
                Bounds rb = r.bounds;
                bool floor = grounds.Contains(r) || (rb.size.y < 0.5f && rb.size.x > arena.width * 0.5f && rb.size.z > arena.height * 0.5f);
                bool changed = false, isCrate = false, isHull = false;
                for (int i = 0; i < materials.Length; i++)
                {
                    Material m = materials[i];
                    if (m == null) continue;
                    string name = m.name;
                    // The stepped wall shares the floor grid material.
                    if (!floor && name.StartsWith("GridWhite") && r.name.StartsWith("Wall_Prefab"))
                    {
                        materials[i] = Copy(m, HullPanel, .2f, .38f, "bulkhead", true);
                        Surface(r, i, materials[i], "panels");
                        // The two halves have different heights. Keep the low half open above its edge.
                        foreach (BoxCollider section in r.GetComponents<BoxCollider>())
                            if (section.enabled && !section.isTrigger && SquareToWorld(section.transform.rotation))
                                WallDetail(section.bounds, detailLamps);
                    }
                    else if (floor || name.StartsWith("GridWhite"))
                    {
                        materials[i] = Copy(m, DeckSteel, 0.3f, 0.35f);
                        Surface(r, i, materials[i], "tile");
                    }
                    else if (name.StartsWith("Concrete"))
                    {
                        isHull = true;
                        materials[i] = Copy(m, HullPanel, 0.15f, 0.55f);
                        Surface(r, i, materials[i], "panels");
                    }
                    else if (name.StartsWith("GridOrange"))
                    {
                        isCrate = true;
                        bool tunnel = r.name.StartsWith("Tunnel");
                        materials[i] = tunnel ? Copy(m, HullDark, .36f, .36f, "airlock", true)
                            : crate % 3 == 1 ? Copy(m, FoilGold, .55f, .42f, "foil", true)
                            : Copy(m, HullPanel, .2f, .38f, "cargo", true);
                        Surface(r, i, materials[i], tunnel || crate % 3 == 1 ? "metal" : "panels");
                    }
                    else if (name.StartsWith("Blue_Mat") || name.StartsWith("GridBlue") || name.StartsWith("GreyBlue"))
                    {
                        materials[i] = DroneBody.GlowMaterial;
                        r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                        // Wide floor strips: bright enough to guide, not so bright they outshine the drones
                        Paint(r, Cyan, .85f);
                    }
                    else continue;
                    changed = true;
                }
                if (!changed) continue;
                r.sharedMaterials = materials;
                if (isCrate)
                {
                    crateRenderers.Add(r);
                    crate++;
                }
                else if (isHull) hullRenderers.Add(r);
            }
        }
    }

    // The restyled deck, walls and cargo on the maps' surface shader (MapSurface: relief and wear, no
    // extra draws), applied once Dress is done. A slot that Dress gave another finish since (the central
    // command structure's own look, OrbitalPlatform.Centre.cs) keeps it, and nothing under the structure
    // changes.
    private readonly List<(MeshRenderer renderer, int slot, Material restyled, string kind)> surfaced = new();
    private readonly Dictionary<Material, Material> surfaces = new();

    private void Surface(MeshRenderer r, int slot, Material restyled, string kind) => surfaced.Add((r, slot, restyled, kind));

    private void SurfaceArena()
    {
        if (!MapSurface.Supported)
        {
            surfaced.Clear();
            return;
        }
        Transform structure = null;
        foreach (GameObject root in gameObject.scene.GetRootGameObjects())
            if ((structure = FindNamed(root.transform, "Structure_Prefab")) != null) break;
        foreach (var (r, slot, restyled, kind) in surfaced)
        {
            if (r == null || (structure != null && r.transform.IsChildOf(structure))) continue;
            Material[] materials = r.sharedMaterials;
            if (slot >= materials.Length || materials[slot] != restyled || !restyled.HasProperty("_BaseColor")) continue;
            if (!surfaces.TryGetValue(restyled, out Material made))
            {
                // Simple Lit has no metallic: darken the colour about as much as Lit's metallic did
                Color color = restyled.GetColor("_BaseColor");
                float metallic = restyled.HasProperty("_Metallic") ? restyled.GetFloat("_Metallic") : 0f;
                color = new Color(color.r, color.g, color.b) * (1f - .7f * metallic);
                float smoothness = restyled.HasProperty("_Smoothness") ? restyled.GetFloat("_Smoothness") : .35f;
                made = MapSurface.Create(kind, color, smoothness, 0f, false);
                made.name = restyled.name + " surface";
                surfaces[restyled] = made;
            }
            materials[slot] = made;
            r.sharedMaterials = materials;
        }
        surfaced.Clear();
    }

    private Material Copy(Material original, Color color, float metallic, float smoothness, string variant = "", bool clean = false)
    {
        var key = (original, variant);
        if (restyled.TryGetValue(key, out Material copy)) return copy;
        copy = new Material(original) { name = original.name + " (satellite " + variant + ")" };
        if (clean)
        {
            if (copy.HasProperty("_BaseMap")) copy.SetTexture("_BaseMap", null);
            if (copy.HasProperty("_MainTex")) copy.SetTexture("_MainTex", null);
            // Starter Assets also draws the grid through emission and the normal map.
            // Clear both on the panel copy only. The deck still uses the original pattern.
            if (copy.HasProperty("_EmissionMap")) copy.SetTexture("_EmissionMap", null);
            if (copy.HasProperty("_EmissionColor")) copy.SetColor("_EmissionColor", Color.black);
            if (copy.HasProperty("_BumpMap")) copy.SetTexture("_BumpMap", null);
            copy.DisableKeyword("_EMISSION");
            copy.DisableKeyword("_NORMALMAP");
        }
        if (copy.HasProperty("_BaseColor")) copy.SetColor("_BaseColor", color);
        if (copy.HasProperty("_Color")) copy.SetColor("_Color", color);
        if (copy.HasProperty("_Metallic")) copy.SetFloat("_Metallic", metallic);
        if (copy.HasProperty("_Smoothness")) copy.SetFloat("_Smoothness", smoothness);
        restyled[key] = copy;
        return copy;
    }

    #endregion

    // The deck's thickness, a narrower stage under it and a core hanging below with lit bands
    private void BuildHull()
    {
        Vector2 c = deck.center;
        Box("Structural Deck", At(c.x, -1.5f, c.y), new Vector3(deck.width, 2.9f, deck.height), HullDark);
        Box("Satellite Bus", At(c.x, -4.6f, c.y), new Vector3(deck.width * 0.72f, 3.4f, deck.height * 0.68f), Hull);
        Foil(Box("Insulated Service Bus", At(c.x, -7.3f, c.y), new Vector3(deck.width * 0.46f, 2.4f, deck.height * 0.44f), Hull));

        var panels = new List<Matrix4x4>();
        var rails = new List<Matrix4x4>();
        foreach (int side in new[] { -1, 1 })
        {
            float z = c.y + side * deck.height * 0.5f;
            float x = c.x + side * deck.width * 0.5f;
            int nx = Mathf.Max(2, Mathf.CeilToInt(deck.width / 5f));
            int nz = Mathf.Max(2, Mathf.CeilToInt(deck.height / 5f));
            float dx = deck.width / nx, dz = deck.height / nz;
            for (int i = 0; i < nx; i++)
            {
                float px = deck.xMin + (i + 0.5f) * dx;
                AddBox(panels, At(px, -1.5f, z + side * 0.14f), Quaternion.identity, new Vector3(dx - 0.20f, 2.35f, 0.28f));
                AddBox(rails, At(px, -0.55f, z + side * 0.31f), Quaternion.identity, new Vector3(dx - 0.5f, 0.12f, 0.10f));
            }
            for (int i = 0; i < nz; i++)
            {
                float pz = deck.yMin + (i + 0.5f) * dz;
                AddBox(panels, At(x + side * 0.14f, -1.5f, pz), Quaternion.identity, new Vector3(0.28f, 2.35f, dz - 0.20f));
                AddBox(rails, At(x + side * 0.31f, -0.55f, pz), Quaternion.identity, new Vector3(0.10f, 0.12f, dz - 0.5f));
            }

            // Insulated avionics packs and small attitude-control thrusters on the lower bus.
            foreach (int end in new[] { -1, 1 })
            {
                Vector3 pod = At(c.x + side * deck.width * 0.27f, -5.8f, c.y + end * deck.height * 0.26f);
                Foil(Box("Avionics Blanket", pod, new Vector3(5.6f, 2.1f, 4.5f), Hull));
                Vector3 nozzle = pod + new Vector3(side * 3f, -0.7f, end * 1.5f);
                Quaternion q = Quaternion.FromToRotation(Vector3.up, new Vector3(side, 0f, end).normalized);
                Part("Thruster Housing", PrimitiveType.Cylinder, nozzle, q, new Vector3(1.1f, 0.65f, 1.1f), Frame);
                Part("Thruster Aperture", PrimitiveType.Cylinder, nozzle + q * Vector3.up * 0.68f, q, new Vector3(0.75f, 0.05f, 0.75f), HullDark);
            }
        }
        Merged("Segmented Hull Cladding", PrimitiveType.Cube, panels, Hull, false);
        Merged("Hull Fastening Rails", PrimitiveType.Cube, rails, Frame, false);

        Part("Service Core", PrimitiveType.Cylinder, At(c.x, -11f, c.y), Quaternion.identity, new Vector3(12f, 3f, 12f), HullDark);
        Part("Core Coupling", PrimitiveType.Cylinder, At(c.x, -8.3f, c.y), Quaternion.identity, new Vector3(12.5f, 0.35f, 12.5f), Frame);
        Part("Core End Cap", PrimitiveType.Cylinder, At(c.x, -14f, c.y), Quaternion.identity, new Vector3(10f, 0.3f, 10f), Hull);
        var ribs = new List<Matrix4x4>();
        for (int i = 0; i < 12; i++)
        {
            float a = i * Mathf.PI / 6f;
            AddBox(ribs, At(c.x + 6f * Mathf.Sin(a), -11f, c.y + 6f * Mathf.Cos(a)),
                Quaternion.Euler(0f, i * 30f, 0f), new Vector3(0.3f, 5.4f, 0.35f));
        }
        Merged("Service Core Ribs", PrimitiveType.Cube, ribs, Frame, false);
    }

    // Light strips round the deck's edge and down its side, and amber lights chasing round the rim
    private void BuildRim()
    {
        Vector2 c = deck.center;
        var frames = new List<Matrix4x4>();
        var lights = new List<Matrix4x4>();
        foreach (int side in new[] { -1, 1 })
        {
            float z = c.y + side * (deck.height * 0.5f - 0.35f);
            float x = c.x + side * (deck.width * 0.5f - 0.35f);
            AddBox(frames, At(c.x, 0.13f, z), Quaternion.identity, new Vector3(deck.width - 0.9f, 0.22f, 0.55f));
            AddBox(frames, At(x, 0.13f, c.y), Quaternion.identity, new Vector3(0.55f, 0.22f, deck.height - 0.9f));
            for (float px = deck.xMin + 3f; px < deck.xMax - 2f; px += 6f)
                AddBox(lights, At(px, 0.26f, z), Quaternion.identity, new Vector3(1.3f, 0.04f, 0.15f));
            for (float pz = deck.yMin + 3f; pz < deck.yMax - 2f; pz += 6f)
                AddBox(lights, At(x, 0.26f, pz), Quaternion.identity, new Vector3(0.15f, 0.04f, 1.3f));
            Blink(Box("Navigation Beacon", At(x, 0.6f, z), new Vector3(0.4f, 0.3f, 0.4f), side < 0 ? Red : Amber, lit: true),
                side < 0 ? Red : Amber, 2.6f, side < 0 ? 0f : 0.5f);
        }
        Merged("Deck Edge Rails", PrimitiveType.Cube, frames, Frame, false);
        Merged("Recessed Work Lights", PrimitiveType.Cube, lights, WorkLight, true);
    }

    // Two truss arms out from each side along x, with a wing of solar panels at the end
    private void BuildSolarWings()
    {
        Vector2 c = deck.center;
        var truss = new List<Matrix4x4>();
        var frames = new List<Matrix4x4>();
        var cells = new List<Matrix4x4>();
        var alternate = new List<Matrix4x4>();
        var traces = new List<Matrix4x4>();
        foreach (int side in new[] { -1, 1 })
        {
            float start = side < 0 ? deck.xMin : deck.xMax;
            const float length = 12f;
            float end = start + side * length;
            // A short articulated root truss with actual diagonal bracing.
            foreach (float dz in new[] { -2.2f, 2.2f })
            {
                float z = c.y + dz;
                Vector3 lower = At(start, -1.8f, z), upper = At(start, 0.5f, z);
                Vector3 lowerEnd = At(end, -1.8f, z), upperEnd = At(end, 0.5f, z);
                AddBeam(truss, lower, lowerEnd, 0.36f);
                AddBeam(truss, upper, upperEnd, 0.36f);
                for (int i = 0; i < 4; i++)
                {
                    float x0 = start + side * i * 3f, x1 = x0 + side * 3f;
                    AddBeam(truss, At(x0, -1.8f, z), At(x0, 0.5f, z), 0.22f);
                    AddBeam(truss, At(x0, i % 2 == 0 ? -1.8f : 0.5f, z), At(x1, i % 2 == 0 ? 0.5f : -1.8f, z), 0.20f);
                }
                AddBeam(truss, lowerEnd, upperEnd, 0.22f);
            }
            Part("Solar Array Drive", PrimitiveType.Cylinder, At(end, 0.4f, c.y), Quaternion.Euler(0f, 0f, 90f),
                new Vector3(2.4f, 1.1f, 2.4f), Frame);

            // Four long hinged blankets extend outward from each drive. Tilt the complete assembly
            // toward the arena so players can recognize the blue photovoltaic cells at eye height.
            Quaternion rotation = Quaternion.Euler(0f, 0f, side * 18f);
            Vector3 origin = At(end + side * 1.8f, 0.7f, c.y);
            Vector3 Local(float x, float y, float z) => origin + rotation * new Vector3(side * x, y, z);
            const float panelLength = 12f, panelWidth = 22f;
            for (int panel = 0; panel < 4; panel++)
            {
                float x = panel * (panelLength + 0.7f) + panelLength * 0.5f;
                AddBox(frames, Local(x, 0f, 0f), rotation, new Vector3(panelLength, 0.24f, panelWidth));
                // Dark-blue cell field with actual narrow silver interconnects, not a flat rectangle.
                const int cols = 6, rows = 10;
                float cellX = (panelLength - 0.5f) / cols, cellZ = (panelWidth - 0.5f) / rows;
                for (int ix = 0; ix < cols; ix++)
                for (int iz = 0; iz < rows; iz++)
                {
                    float px = x - (panelLength - 0.5f) * 0.5f + (ix + 0.5f) * cellX;
                    float pz = -(panelWidth - 0.5f) * 0.5f + (iz + 0.5f) * cellZ;
                    var batch = (ix + iz + panel) % 3 == 0 ? alternate : cells;
                    AddBox(batch, Local(px, 0.14f, pz), rotation, new Vector3(cellX - 0.075f, 0.035f, cellZ - 0.075f));
                    AddBox(batch, Local(px, -0.14f, pz), rotation, new Vector3(cellX - 0.075f, 0.035f, cellZ - 0.075f));
                }
                // A central backbone, panel edge busbars and visible hinge housings.
                AddBox(traces, Local(x, 0.18f, 0f), rotation, new Vector3(panelLength, 0.055f, 0.13f));
                foreach (float z in new[] { -panelWidth * 0.5f + 0.18f, panelWidth * 0.5f - 0.18f })
                {
                    AddBox(traces, Local(x, 0.15f, z), rotation, new Vector3(panelLength, 0.06f, 0.20f));
                    if (panel < 3)
                        AddBox(traces, Local(x + panelLength * 0.5f + 0.35f, 0f, z), rotation, new Vector3(0.9f, 0.38f, 0.7f));
                }
            }
            Vector3 tip = Local(4f * panelLength + 3f * 0.7f - 0.3f, 0.3f, 0f);
            Blink(Part("Array Tip Beacon", PrimitiveType.Sphere, tip, Quaternion.identity, Vector3.one * 0.5f, Red, lit: true), Red, 2.2f, side < 0 ? 0f : 0.5f);
        }
        Merged("Array Root Trusses", PrimitiveType.Cube, truss, HullDark, false);
        Merged("Solar Blanket Frames", PrimitiveType.Cube, frames, Frame, false);
        Merged("Photovoltaic Cells", PrimitiveType.Cube, cells, Solar, false);
        Merged("Photovoltaic Cells Alternate", PrimitiveType.Cube, alternate, SolarAlternate, false);
        Merged("Solar Busbars and Hinges", PrimitiveType.Cube, traces, Hull, false);
    }

    // White radiator panels out from the near and far sides, edge-on to the sun's warmth
    private void BuildRadiators()
    {
        Vector2 c = deck.center;
        var backing = new List<Matrix4x4>();
        var fins = new List<Matrix4x4>();
        var rails = new List<Matrix4x4>();
        foreach (int side in new[] { -1, 1 })
        {
            float edge = side < 0 ? deck.yMin : deck.yMax;
            // Keep the dish and docking arm's corner clear. Two radiator assemblies per end.
            foreach (float offset in new[] { -0.12f, 0.12f })
            {
                float x = c.x + offset * deck.width;
                Vector3 pivot = At(x, -0.8f, edge + side * 5f);
                Beam("Radiator Support", At(x, -1.4f, edge), pivot, 0.65f, HullDark);
                Quaternion q = Quaternion.Euler(-side * 50f, 0f, 0f);
                Vector3 panel = pivot + q * new Vector3(0f, 0f, side * 5f);
                AddBox(backing, panel, q, new Vector3(5.8f, 0.25f, 9.6f));
                for (int i = 0; i < 12; i++)
                    AddBox(fins, panel + q * new Vector3(-2.55f + i * 0.46f, 0.18f, 0f), q, new Vector3(0.27f, 0.12f, 9.15f));
                foreach (float z in new[] { -4.6f, 4.6f })
                    AddBox(rails, panel + q * new Vector3(0f, 0.27f, z), q, new Vector3(5.8f, 0.13f, 0.23f));
            }
        }
        Merged("Radiator Backplates", PrimitiveType.Cube, backing, Frame, false);
        Merged("Thermal Radiator Fins", PrimitiveType.Cube, fins, Hull, false);
        Merged("Radiator Manifolds", PrimitiveType.Cube, rails, HullDark, false);
    }

    // A docking arm reaching out below the far corner, with a servicing spacecraft parked on it
    private void BuildDock()
    {
        Vector3 root = At(deck.xMax - 8f, -3f, deck.yMax);
        Vector3 end = root + new Vector3(10f, -3f, 16f);
        Vector3 along = end - root;
        Beam("Dock Arm", root, end, 1.6f, HullDark);
        Quaternion heading = Quaternion.LookRotation(along.normalized, Vector3.up);
        Quaternion axial = heading * Quaternion.Euler(90f, 0f, 0f);
        Part("Dock Collar", PrimitiveType.Cylinder, end, axial, new Vector3(4f, 0.8f, 4f), Hull);
        Part("Dock Seal", PrimitiveType.Cylinder, end + heading * Vector3.forward * 0.85f, axial, new Vector3(3.2f, 0.15f, 3.2f), HullDark);

        // A compact uncrewed servicing vehicle, rather than an aircraft with wings in vacuum.
        Vector3 body = end + heading * Vector3.forward * 5.2f;
        Vector3 Local(float x, float y, float z) => body + heading * new Vector3(x, y, z);
        Part("Service Vehicle Body", PrimitiveType.Cylinder, body, axial, new Vector3(4.2f, 3.4f, 4.2f), Hull);
        Part("Service Vehicle Collar", PrimitiveType.Cylinder, Local(0f, 0f, -3.7f), axial, new Vector3(2.8f, 0.4f, 2.8f), Frame);
        Part("Service Vehicle Aft Ring", PrimitiveType.Cylinder, Local(0f, 0f, 3.4f), axial, new Vector3(4.3f, 0.25f, 4.3f), Frame);
        Foil(Part("Service Vehicle Avionics", PrimitiveType.Cube, Local(0f, 1.8f, 0f), heading, new Vector3(2.2f, 0.65f, 3.6f), Hull));
        foreach (int side in new[] { -1, 1 })
        {
            Part("Vehicle RCS Pod", PrimitiveType.Cube, Local(side * 2.05f, 0f, 1.6f), heading, new Vector3(0.9f, 1.3f, 1.8f), Frame);
            Part("Vehicle Sensor", PrimitiveType.Cube, Local(side * 1.1f, 1.45f, -2.5f), heading, new Vector3(0.5f, 0.5f, 0.6f), HullDark);
            Part("Vehicle Engine", PrimitiveType.Cylinder, Local(side * 1.05f, 0f, 3.95f), axial, new Vector3(1.35f, 0.55f, 1.35f), Frame);
            Part("Vehicle Engine Recess", PrimitiveType.Cylinder, Local(side * 1.05f, 0f, 4.51f), axial, new Vector3(0.92f, 0.045f, 0.92f), HullDark);
        }
        Blink(Part("Service Vehicle Beacon", PrimitiveType.Sphere, Local(0f, 2.3f, 1.5f), Quaternion.identity, Vector3.one * 0.4f, Red, lit: true), Red, 1.5f, 0.2f);
    }

    // Antenna masts at two corners, just outside the walls, with red beacons
    private void BuildMasts()
    {
        foreach (Vector2 corner in new[] { new Vector2(deck.xMin + 1.5f, deck.yMin + 1.5f), new Vector2(deck.xMax - 1.5f, deck.yMax - 1.5f) })
        {
            Box("Mast", At(corner.x, 11f, corner.y), new Vector3(0.35f, 22f, 0.35f), HullDark);
            Box("Mast Foot", At(corner.x, 0.6f, corner.y), new Vector3(1.5f, 1.2f, 1.5f), Hull);
            Box("Telemetry Equipment", At(corner.x, 2f, corner.y), new Vector3(0.9f, 1.4f, 0.9f), Frame);
            Quaternion facing = Quaternion.Euler(-35f, corner.x > deck.center.x ? 45f : -135f, 0f);
            int head = transform.childCount;
            BuildReflector("Telemetry Reflector", At(corner.x, 18f, corner.y), facing, 1.8f, 0.55f);
            Vector3 hub = At(corner.x, 18f, corner.y);
            Beam("Telemetry Feed", hub, hub + facing * Vector3.forward * 1.5f, 0.12f, Frame);
            // The telemetry dishes turn slowly round their masts, the two in opposite directions
            Gather("Telemetry Head", hub, head).gameObject.AddComponent<Spin>().speed = corner.x > deck.center.x ? 5f : -5f;
            Blink(Part("Mast Beacon", PrimitiveType.Sphere, At(corner.x, 22.4f, corner.y), Quaternion.identity, Vector3.one * 0.6f, Red, lit: true), Red, 1.6f, corner.x > deck.center.x ? 0.5f : 0f);
        }
    }
}
