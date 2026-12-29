using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using TMPro;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.AI;
using UnityEngine.Experimental.Rendering;
using UnityEngine.SceneManagement;

// Checks Test Site 07 as a game map and draws pictures of it: Capshots > Test Site 07 > Validate /
// Capture Views. Both open the saved scene as a preview copy (its own physics), so nothing open in
// the editor is touched.
//
// Validate uses the standing player capsule and tick-based PvP movement samples.
//  - every spawn point stands clear on the ground
//  - the walkable mesh joins every spawn, objective and lane, upstairs included, and the lanes join
//    up without passing through a spawn
//  - no line of sight from one team's spawn area into the other's
//  - sampled jumps to elevated surfaces and outside walls (roofs, signs)
//  - no missing scripts, meshes, materials or prefabs
// The report goes to the console and Temp/TestSite07/validation.txt.
namespace TestSite07
{
    public static class Validator
    {
        public const string OutDir = "Temp/TestSite07";
        private static readonly Rect SpawnA = Rect.MinMaxRect(35f, 3f, 85f, 14f);
        private static readonly Rect SpawnB = Rect.MinMaxRect(35f, 76f, 85f, 87f);
        // Where standing above 3 m is meant to be possible: the radio workshop's upper floor,
        // balcony and stairs
        private static readonly Rect UpstairsArea = Rect.MinMaxRect(85.5f, 38.5f, 112f, 58.5f);

        [MenuItem("Capshots/Test Site 07/Validate")]
        public static string Validate()
        {
            Directory.CreateDirectory(OutDir);
            var report = new StringBuilder();
            int problems = 0;
            void Problem(string text) { problems++; report.AppendLine("  PROBLEM: " + text); }

            Scene scene = OpenPreview(Builder.ScenePath);
            NavMeshDataInstance navInstance = default;
            try
            {
                TestSiteRoutes.Install(scene);
                PhysicsScene physics = scene.GetPhysicsScene();
                Physics.SyncTransforms();
                GameObject[] roots = scene.GetRootGameObjects();
                Player pilot = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Resources/Player.prefab").GetComponent<Player>();
                CharacterController body = pilot.GetComponent<CharacterController>();
                float apex = MovementRules.JumpApex(pilot.jumpForce * MovementRules.LegacyStep,
                    Physics.gravity.y, 1f / MovementRules.SimulationHz);
                float eye = pilot.normalCam.transform.localPosition.y - pilot.bodyBottom;
                int ground = Kit.Ground, glass = Kit.GlassLayer;
                int solidMask = ~((1 << 6) | (1 << 7) | (1 << 8) | (1 << 9) | (1 << 10) | (1 << 2) | (1 << 5));
                int sightMask = solidMask & ~(1 << glass);

                // ------------------------------------------------ references
                report.AppendLine("References");
                int missingScripts = 0, missingMeshes = 0, missingMaterials = 0, missingPrefabs = 0;
                int objects = 0, renderers = 0, colliders = 0, triangles = 0;
                var mats = new HashSet<Material>();
                foreach (GameObject r in roots)
                    foreach (Transform t in r.GetComponentsInChildren<Transform>(true))
                    {
                        objects++;
                        missingScripts += GameObjectUtility.GetMonoBehavioursWithMissingScriptCount(t.gameObject);
                        if (PrefabUtility.IsPrefabAssetMissing(t.gameObject)) missingPrefabs++;
                        if (t.TryGetComponent(out MeshFilter mf) && mf.sharedMesh == null) missingMeshes++;
                        if (t.TryGetComponent(out MeshRenderer mr))
                        {
                            renderers++;
                            foreach (Material m in mr.sharedMaterials) { if (m == null) missingMaterials++; else mats.Add(m); }
                            if (mf != null && mf.sharedMesh != null && mr.enabled && t.GetComponent<TextMeshPro>() == null) triangles += mf.sharedMesh.triangles.Length / 3;
                        }
                        colliders += t.GetComponents<Collider>().Length;
                    }
                report.AppendLine($"  {objects} objects, {renderers} renderers, {colliders} colliders, {mats.Count} materials, {triangles:N0} triangles");
                if (missingScripts > 0) Problem($"{missingScripts} missing scripts");
                if (missingMeshes > 0) Problem($"{missingMeshes} missing meshes");
                if (missingMaterials > 0) Problem($"{missingMaterials} missing materials");
                if (missingPrefabs > 0) Problem($"{missingPrefabs} missing prefabs");

                Manager manager = Find<Manager>(roots);
                if (manager == null) Problem("no Manager");
                else
                {
                    if (manager.spawnPoints == null || manager.spawnPoints.Length == 0) Problem("the Manager has no spawn points");
                    else if (manager.spawnPoints.Any(s => s == null)) Problem("the Manager has empty spawn point slots");
                    if (manager.mapcam == null) Problem("the Manager has no map camera");
                    if (manager.GetComponent<Fusion.NetworkObject>() == null) Problem("the Manager has no NetworkObject");
                }

                // ------------------------------------------------ spawn points
                report.AppendLine("Spawn points");
                List<SpawnSide> sides = FindAll<SpawnSide>(roots);
                int teamA = sides.Count(s => s.team == 0 && !s.freeForAllOnly), teamB = sides.Count(s => s.team == 1 && !s.freeForAllOnly), ffa = sides.Count(s => s.freeForAllOnly);
                report.AppendLine($"  {teamA} team A, {teamB} team B, {ffa} free-for-all only");
                foreach (SpawnSide s in sides)
                {
                    Vector3 p = s.transform.position;
                    if (physics.OverlapCapsule(p + Vector3.down * 0.4f, p + Vector3.up * 0.5f, 0.48f, new Collider[1], solidMask, QueryTriggerInteraction.Ignore) > 0)
                        Problem($"{s.name} at {Fmt(p)} is inside something");
                    if (!physics.Raycast(p, Vector3.down, out RaycastHit floor, 1.6f, solidMask, QueryTriggerInteraction.Ignore))
                        Problem($"{s.name} at {Fmt(p)} has no ground under it");
                    else if (floor.distance > 1.2f) Problem($"{s.name} is {floor.distance - 1f:0.00} m above the ground");
                    if (!s.freeForAllOnly)
                    {
                        Rect area = s.team == 0 ? SpawnA : SpawnB;
                        if (!area.Contains(new Vector2(p.x, p.z))) Problem($"{s.name} at {Fmt(p)} is outside its team's spawn area");
                    }
                    if (p.x < 1f || p.x > Layout.SizeX - 1f || p.z < 1f || p.z > Layout.SizeZ - 1f) Problem($"{s.name} is outside the map");
                }
                // Spawns of one team should be about as far from the middle as the other's
                var objectives = FindAll<ObjectiveMarker>(roots).OrderBy(o => o.label).ToList();

                // ------------------------------------------------ walkable mesh
                report.AppendLine("Walkable mesh (player-sized agent)");
                // (CollectSources doesn't see preview scenes; the map's colliders are all boxes)
                var sources = new List<NavMeshBuildSource>();
                foreach (GameObject r in roots)
                    foreach (BoxCollider box in r.GetComponentsInChildren<BoxCollider>(true))
                    {
                        if (box.isTrigger || !box.enabled || !box.gameObject.activeInHierarchy || ((1 << box.gameObject.layer) & solidMask) == 0) continue;
                        sources.Add(new NavMeshBuildSource
                        {
                            shape = NavMeshBuildSourceShape.Box,
                            size = box.size,
                            transform = box.transform.localToWorldMatrix * Matrix4x4.Translate(box.center),
                            area = 0,
                            component = box,
                        });
                    }
                NavMeshBuildSettings settings = NavMesh.GetSettingsByID(0);
                settings.agentRadius = body.radius;
                settings.agentHeight = body.height;
                settings.agentClimb = body.stepOffset;
                settings.agentSlope = body.slopeLimit;
                settings.overrideVoxelSize = true;
                settings.voxelSize = 0.1f;
                var bounds = new Bounds(new Vector3(60f, 5f, 45f), new Vector3(124f, 24f, 94f));
                NavMeshData data = NavMeshBuilder.BuildNavMeshData(settings, sources, bounds, Vector3.zero, Quaternion.identity);
                navInstance = NavMesh.AddNavMeshData(data);
                var filter = new NavMeshQueryFilter { agentTypeID = settings.agentTypeID, areaMask = NavMesh.AllAreas };
                NavMeshTriangulation tri = NavMesh.CalculateTriangulation();
                report.AppendLine($"  {sources.Count} sources, {tri.indices.Length / 3} walkable triangles");
                if (tri.indices.Length == 0) Problem("the walkable mesh came out empty");

                var places = new List<(string name, Vector3 at)>();
                foreach (ObjectiveMarker o in objectives) places.Add(("objective " + o.label, o.transform.position));
                places.Add(("west lane, diner alley", new Vector3(8f, 0.1f, 47f)));
                places.Add(("west lane, backyards", new Vector3(14f, 0.1f, 16f)));
                places.Add(("west lane, depot yard", new Vector3(14f, 0.1f, 80f)));
                places.Add(("east lane, service alley", new Vector3(112.5f, 0.1f, 45f)));
                places.Add(("east lane, garage", new Vector3(100f, 0.2f, 21f)));
                places.Add(("east lane, utility yards", new Vector3(104f, 0.1f, 74f)));
                places.Add(("diner kitchen", new Vector3(20f, 0.2f, 49f)));
                places.Add(("workshop storage", new Vector3(92f, 0.2f, 42f)));
                places.Add(("workshop indoor stair", new Vector3(86f + TestSiteRoutes.WorkshopStairX + 4f, 2.25f, 40.65f)));
                places.Add(("workshop stair landing", new Vector3(106.7f, 4.5f, 40.65f)));
                places.Add(("workshop control room", new Vector3(95f, 4.6f, 50f)));
                places.Add(("workshop balcony", new Vector3(110f, 4.6f, 46f)));
                places.Add(("CD depot", new Vector3(20f, 0.2f, 69f)));
                foreach (float x in new[] { TestSiteRoutes.DeckX, Layout.SizeX - TestSiteRoutes.DeckX })
                {
                    foreach (float z in new[] { TestSiteRoutes.DeckZ, Layout.SizeZ - TestSiteRoutes.DeckZ })
                    {
                        places.Add(($"survey stand {x}, {z}", new Vector3(x, TestSiteRoutes.DeckHeight, z)));
                        foreach (float dx in new[] { -1.75f, 1.75f })
                            places.Add(($"ground bypass {x + dx}, {z}", new Vector3(x + dx, .12f, z)));
                    }
                }
                foreach (SpawnSide s in sides) places.Add((s.name, s.transform.position + Vector3.down));

                var snapped = new List<(string name, Vector3 at)>();
                foreach (var (name, at) in places)
                {
                    if (NavMesh.SamplePosition(at, out NavMeshHit hit, 1.2f, filter) && CapObjectiveRules.SameDeck(at.y, hit.position.y)) snapped.Add((name, hit.position));
                    else Problem($"{name} at {Fmt(at)} isn't on the walkable mesh");
                }
                // Everything joins up with the first spawn
                var path = new NavMeshPath();
                Vector3 hub = snapped.FirstOrDefault(p => p.name.StartsWith("Spawn A")).at;
                int joined = 0;
                foreach (var (name, at) in snapped)
                {
                    if (NavMesh.CalculatePath(hub, at, filter, path) && path.status == NavMeshPathStatus.PathComplete) joined++;
                    else Problem($"no walking route from team A's spawn to {name}");
                }
                report.AppendLine($"  {joined} of {snapped.Count} places reachable on foot from team A's spawn");

                // Lanes join up without going through a spawn area: the walking route from one lane's
                // middle to another's stays out of both spawn areas
                (string, Vector3)[] lanes =
                {
                    ("west", new Vector3(8f, 0.1f, 47f)), ("centre", new Vector3(60f, 0.2f, 45f)), ("east", new Vector3(112.5f, 0.1f, 45f)),
                };
                for (int i = 0; i < lanes.Length; i++)
                    for (int j = i + 1; j < lanes.Length; j++)
                    {
                        NavMesh.SamplePosition(lanes[i].Item2, out NavMeshHit a, 2f, filter);
                        NavMesh.SamplePosition(lanes[j].Item2, out NavMeshHit b, 2f, filter);
                        if (!NavMesh.CalculatePath(a.position, b.position, filter, path) || path.status != NavMeshPathStatus.PathComplete)
                        {
                            Problem($"no route between the {lanes[i].Item1} and {lanes[j].Item1} lanes");
                            continue;
                        }
                        float length = 0f, maxZ = 0f, minZ = 999f;
                        for (int k = 1; k < path.corners.Length; k++) length += Vector3.Distance(path.corners[k - 1], path.corners[k]);
                        foreach (Vector3 c in path.corners) { maxZ = Mathf.Max(maxZ, c.z); minZ = Mathf.Min(minZ, c.z); }
                        bool throughSpawn = minZ < SpawnA.yMax || maxZ > SpawnB.yMin;
                        report.AppendLine($"  {lanes[i].Item1} - {lanes[j].Item1}: {length:0} m on foot, z {minZ:0}-{maxZ:0}{(throughSpawn ? " (through a spawn!)" : "")}");
                        if (throughSpawn) Problem($"the quickest route between the {lanes[i].Item1} and {lanes[j].Item1} lanes goes through a spawn");
                    }
                // Fairness: walking distance from each team's spawns to each objective
                foreach (ObjectiveMarker o in objectives)
                {
                    float da = MeanPath(sides.Where(s => s.team == 0 && !s.freeForAllOnly), o.transform.position, filter);
                    float db = MeanPath(sides.Where(s => s.team == 1 && !s.freeForAllOnly), o.transform.position, filter);
                    report.AppendLine($"  objective {o.label}: {da:0} m on foot from team A's spawns, {db:0} m from team B's");
                }

                // ------------------------------------------------ spawn to spawn sight
                report.AppendLine("Sight between the spawn areas");
                int lines = 0, clear = 0;
                var examples = new List<string>();
                float[] heights = { eye, eye + 1f, eye + apex };
                foreach (float eyeA in heights)
                foreach (float eyeB in heights)
                    for (float ax = SpawnA.xMin; ax <= SpawnA.xMax + 0.01f; ax += 2.5f)
                        for (float az = SpawnA.yMin; az <= SpawnA.yMax + 0.01f; az += 2.75f)
                            for (float bx = SpawnB.xMin; bx <= SpawnB.xMax + 0.01f; bx += 2.5f)
                                for (float bz = SpawnB.yMin; bz <= SpawnB.yMax + 0.01f; bz += 2.75f)
                                {
                                    Vector3 a = new Vector3(ax, eyeA, az), b = new Vector3(bx, eyeB, bz);
                                    lines++;
                                    if (!physics.Raycast(a, b - a, (b - a).magnitude, sightMask, QueryTriggerInteraction.Ignore))
                                    {
                                        clear++;
                                        if (examples.Count < 12) examples.Add($"{Fmt(a)} - {Fmt(b)}");
                                    }
                                }
                report.AppendLine($"  {clear} of {lines} lines clear (standing, +1 m and apex, {eye:0.00} to {eye + apex:0.00} m)");
                if (clear > 0) Problem($"the spawn areas can see each other, e.g. {string.Join("; ", examples)}");

                // ------------------------------------------------ out-of-reach surfaces
                report.AppendLine($"Traversal at {MovementRules.SimulationHz} Hz, apex {apex:0.00} m, base movement modifiers");
                Reach(physics, roots, solidMask, filter, hub, pilot, body, apex, report, Problem);

                // ------------------------------------------------ boundary
                report.AppendLine("Boundary");
                var walls = new List<BoxCollider>();
                foreach (GameObject r in roots)
                {
                    Transform b = r.transform.Find("Bounds");
                    if (b != null) walls.AddRange(b.GetComponentsInChildren<BoxCollider>());
                }
                if (walls.Count != 4) Problem($"{walls.Count} boundary walls (expected 4)");
                foreach (BoxCollider w in walls) if (w.bounds.max.y < 15f) Problem($"{w.name} is only {w.bounds.max.y:0.0} m tall");
                report.AppendLine($"  {walls.Count} walls, {walls.Select(w => w.bounds.max.y).DefaultIfEmpty(0).Min():0} m tall");
            }
            finally
            {
                if (navInstance.valid) NavMesh.RemoveNavMeshData(navInstance);
                EditorSceneManager.ClosePreviewScene(scene);
            }

            string text = $"Test Site 07 validation, {DateTime.Now:yyyy-MM-dd HH:mm}: {(problems == 0 ? "no problems" : problems + " problems")}\n{report}";
            File.WriteAllText(Path.Combine(OutDir, "validation.txt"), text);
            if (problems == 0) Debug.Log(text);
            else Debug.LogWarning(text);
            return text;
        }

        private static float MeanPath(IEnumerable<SpawnSide> spawns, Vector3 to, NavMeshQueryFilter filter)
        {
            var path = new NavMeshPath();
            float total = 0f;
            int n = 0;
            NavMesh.SamplePosition(to, out NavMeshHit end, 2f, filter);
            foreach (SpawnSide s in spawns)
            {
                if (!NavMesh.SamplePosition(s.transform.position + Vector3.down, out NavMeshHit start, 2f, filter)) continue;
                if (!NavMesh.CalculatePath(start.position, end.position, filter, path) || path.status != NavMeshPathStatus.PathComplete) continue;
                for (int k = 1; k < path.corners.Length; k++) total += Vector3.Distance(path.corners[k - 1], path.corners[k]);
                n++;
            }
            return n > 0 ? total / n : float.NaN;
        }

        private class Top
        {
            public string name;
            public Rect rect;
            public float y;
            public BoxCollider box;
            public string move;
            public Vector3 landing;
            public bool reached;
            public Top from;
        }

        // Sample a straight approach from the connected floor or a previously reached top.
        // Use the preview scene exclusively. A bounding rectangle alone cannot prove a landing.
        private static void Reach(PhysicsScene physics, GameObject[] roots, int solidMask, NavMeshQueryFilter filter,
            Vector3 hub, Player pilot, CharacterController body, float apex, StringBuilder report, Action<string> problem)
        {
            var tops = new List<Top>();
            var hits = new Collider[1];
            var path = new NavMeshPath();
            float radius = body.radius - .01f;
            Vector3 low = Vector3.up * body.radius, high = Vector3.up * (body.height - body.radius);
            bool Clear(Vector3 at) => physics.OverlapCapsule(at + low, at + high, radius, hits, solidMask,
                QueryTriggerInteraction.Ignore) == 0;
            bool Walkable(Vector3 at) =>
                NavMesh.SamplePosition(at, out NavMeshHit hit, .55f, filter) &&
                Mathf.Abs(hit.position.y - at.y) < .35f &&
                NavMesh.CalculatePath(hub, hit.position, filter, path) && path.status == NavMeshPathStatus.PathComplete;

            foreach (GameObject root in roots)
                foreach (BoxCollider box in root.GetComponentsInChildren<BoxCollider>())
                {
                    if (!box.enabled || box.isTrigger || ((1 << box.gameObject.layer) & solidMask) == 0 ||
                        Vector3.Dot(box.transform.up, Vector3.up) < .995f) continue;
                    Bounds b = box.bounds;
                    if (b.size.x < .1f || b.size.z < .1f || b.max.y < .5f ||
                        b.center.x < -2f || b.center.x > Layout.SizeX + 2f ||
                        b.center.z < -2f || b.center.z > Layout.SizeZ + 2f) continue;
                    if (box.transform.parent != null && box.transform.parent.name == "Bounds") continue;
                    Vector3 centre = new Vector3(b.center.x, b.max.y, b.center.z);
                    bool walked = Clear(centre) && Walkable(centre);
                    tops.Add(new Top
                    {
                        box = box, name = PathOf(box.transform), y = b.max.y,
                        rect = Rect.MinMaxRect(b.min.x, b.min.z, b.max.x, b.max.z),
                        landing = centre, reached = walked, move = "walk"
                    });
                }

            var tuning = new MovementRules.Tuning
            {
                accel = pilot.groundAcceleration, sprintAccel = pilot.sprintAcceleration,
                airAccel = pilot.airAcceleration, airDrag = pilot.airDrag, airSoftCap = pilot.SprintSpeed
            };
            float jump = pilot.jumpForce * MovementRules.LegacyStep;
            float burst = pilot.WalkSpeed * pilot.slideModifier;
            float dash = pilot.WalkSpeed * pilot.dashModifier;
            float slide = MovementRules.SteerSlide(Vector2.right, burst, Vector2.right, pilot.slideSteering,
                pilot.slideFriction, pilot.WalkSpeed * pilot.crouchModifier, pilot.SprintSpeed,
                1f / MovementRules.SimulationHz).magnitude;
            var moves = new (string name, float speed, int dash)[]
            {
                ("jump", pilot.WalkSpeed, -1), ("sprint jump", pilot.SprintSpeed, -1),
                ("slide jump", slide, -1), ("dash", pilot.SprintSpeed, 1),
                ("slide + dash", slide, Mathf.Max(1, Mathf.FloorToInt(jump / -Physics.gravity.y * MovementRules.SimulationHz)))
            };
            // Verify the marked lines independently of the optional roof search.
            // A walkable stand alone does not prove its air approach is clear.
            void Crossing(string label, Vector3 start, Vector3 direction, float speed, int dashTick,
                float landingHeight, BoxCollider target, float scale, BoxCollider source = null)
            {
                var samples = new Vector2[MovementRules.SimulationHz * 2];
                var profile = tuning;
                profile.airSoftCap *= scale;
                int last = MovementRules.SampleJump(samples, profile, pilot.WalkSpeed * scale, speed * scale, jump,
                    Physics.gravity.y, dash * scale, dashTick, landingHeight - start.y);
                if (last == 0 || !Supported(start, source))
                {
                    problem($"{label} missing takeoff or insufficient jump height at {Fmt(start)}");
                    return;
                }
                Vector3 previous = start;
                for (int tick = 1; tick <= last; tick++)
                {
                    Vector3 next = start + direction * samples[tick].x + Vector3.up * samples[tick].y;
                    Vector3 delta = next - previous;
                    if (physics.CapsuleCast(previous + low, previous + high, radius, delta.normalized,
                        out RaycastHit obstacle, delta.magnitude, solidMask, QueryTriggerInteraction.Ignore))
                    {
                        problem($"{label} blocked by {PathOf(obstacle.transform)} at {Fmt(obstacle.point)}");
                        return;
                    }
                    previous = next;
                }
                if (!Supported(previous, target)) problem($"{label} has no clear landing at {Fmt(previous)}");
                else report.AppendLine($"  {label} clear from {Fmt(start)} to {Fmt(previous)}");
            }

            BoxCollider Surface(Vector3 at, string owner)
            {
                if (physics.Raycast(at + Vector3.up * .08f, Vector3.down, out RaycastHit hit, .1f,
                    solidMask, QueryTriggerInteraction.Ignore) && hit.collider is BoxCollider box &&
                    PathOf(box.transform).Contains(owner)) return box;
                problem($"Missing {owner} surface at {Fmt(at)}");
                return null;
            }

            // Sweep the full corridor above sidewalk kerbs and sample the floor underneath.
            void Corridor(string label, Vector3 from, Vector3 to, BoxCollider deck = null)
            {
                Vector3 delta = to - from;
                Vector3 start = from + Vector3.up * (deck == null ? .16f : 0f);
                if (!Clear(start) || physics.CapsuleCast(start + low, start + high, radius, delta.normalized,
                    out _, delta.magnitude, solidMask, QueryTriggerInteraction.Ignore))
                    problem($"{label} obstructed between {Fmt(from)} and {Fmt(to)}");
                int count = Mathf.CeilToInt(delta.magnitude / .2f);
                for (int i = 0; i <= count; i++)
                {
                    Vector3 at = Vector3.Lerp(from, to, (float)i / count);
                    if (deck != null ? Supported(at, deck) :
                        physics.Raycast(at + Vector3.up * .18f, Vector3.down, out RaycastHit floor, .24f,
                            solidMask, QueryTriggerInteraction.Ignore) && floor.normal.y > .95f) continue;
                    problem($"{label} missing floor at {Fmt(at)}");
                    break;
                }
            }

            Gun[] forms = pilot.GetComponent<Weapon>()?.loadout;
            if (forms == null || forms.Length == 0) problem("Missing player movement profiles");
            foreach (Gun form in forms ?? Array.Empty<Gun>())
            {
                if (form == null || form.moveSpeedMultiplier <= 0f)
                {
                    problem("Invalid player movement profile");
                    continue;
                }
                const float dt = 1f / MovementRules.SimulationHz;
                float sprint = pilot.SprintSpeed * form.moveSpeedMultiplier;
                Vector2 velocity = Vector2.zero;
                float distance = 0f;
                for (int tick = 0; tick < 2 * MovementRules.SimulationHz && velocity.x < sprint; tick++)
                {
                    velocity = MovementRules.GroundStep(velocity, Vector2.right, sprint,
                        pilot.WalkSpeed * form.moveSpeedMultiplier, tuning, dt);
                    distance += velocity.x * dt;
                }
                if (velocity.x < sprint || distance > TestSiteRoutes.TakeoffZ - TestSiteRoutes.DeckBack)
                    problem($"{form.gunName} needs more runway to sprint from rest ({distance:0.00} m)");
            }

            foreach (float x in new[] { TestSiteRoutes.DeckX, Layout.SizeX - TestSiteRoutes.DeckX })
            foreach (int sign in new[] { 1, -1 })
            {
                Vector3 At(float z, float y = 0f, float dx = 0f) =>
                    new Vector3(x + dx, y, sign > 0 ? z : Layout.SizeZ - z);
                float entry = TestSiteRoutes.StairStart - .8f;
                Corridor("Stair approach", At(entry - 1.5f), At(entry));
                foreach (float dx in new[] { -1.75f, 1.75f })
                {
                    Corridor("Side approach", At(entry, 0f, dx), At(entry));
                    Corridor("Ground bypass", At(entry, 0f, dx), At(TestSiteRoutes.DeckFront + .6f, 0f, dx));
                }
                for (int i = 0; i < 6; i++)
                {
                    Vector3 tread = At(TestSiteRoutes.StairStart + .2f + i * .4f, (i + 1) * .25f);
                    if (Surface(tread, "Survey step") == null || body.stepOffset < .25f ||
                        !Clear(tread + Vector3.up * body.stepOffset)) problem($"Unsafe stair at {Fmt(tread)}");
                }
                const float height = TestSiteRoutes.DeckHeight;
                BoxCollider source = Surface(At(TestSiteRoutes.DeckZ, height), "Survey stand");
                BoxCollider target = Surface(At(Layout.SizeZ - TestSiteRoutes.DeckZ, height), "Survey stand");
                if (source == null || target == null) continue;
                Vector3 line = At(TestSiteRoutes.TakeoffZ, height);
                Corridor("Survey runway", At(TestSiteRoutes.DeckBack + .01f, height), line, source);
                foreach (Gun form in forms ?? Array.Empty<Gun>())
                    if (form != null && form.moveSpeedMultiplier > 0f)
                        Crossing($"Survey dash {form.gunName}", line, Vector3.forward * sign, pilot.SprintSpeed,
                            1, height, target, form.moveSpeedMultiplier, source);
            }
            BoxCollider balcony = Surface(new Vector3(110.5f, 4.5f, 47.05f), "Radio Workshop");
            if (balcony != null)
                foreach (Gun form in forms ?? Array.Empty<Gun>())
                    if (form != null && form.moveSpeedMultiplier > 0f)
                        Crossing($"Trailer to radio balcony {form.gunName}", new Vector3(116.9f, 2.6f, 47.05f),
                            Vector3.left, pilot.WalkSpeed, -1, 4.5f, balcony, form.moveSpeedMultiplier);

            var arcs = new Dictionary<(float rise, int profile), Vector2[]>();
            bool TryJump(Top source, Top target)
            {
                float y = source == null ? 0f : source.y;
                float rise = target.y - y;
                if (rise > apex) return false;
                float gap = source == null ? 0f : Gap(source.rect, target.rect);
                if (gap > Mathf.Max(dash, pilot.SprintSpeed) * 3f) return false;
                for (int profile = 0; profile < moves.Length; profile++)
                {
                    var move = moves[profile];
                    if (!arcs.TryGetValue((rise, profile), out Vector2[] arc))
                    {
                        arc = new Vector2[MovementRules.SimulationHz * 3];
                        int steps = MovementRules.SampleJump(arc, tuning, pilot.WalkSpeed, move.speed,
                            jump, Physics.gravity.y, dash, move.dash, rise);
                        Array.Resize(ref arc, steps + 1);
                        arcs.Add((rise, profile), arc);
                    }
                    int last = arc.Length - 1;
                    if (last == 0 || gap > arc[last].x) continue;
                    float distance = arc[last].x;
                    for (int i = 0; i < 16; i++)
                    {
                        float angle = i * Mathf.PI / 8f;
                        Vector3 dir = new Vector3(Mathf.Cos(angle), 0f, Mathf.Sin(angle));
                        if (source != null && i == 0)
                        {
                            Vector2 delta = target.rect.center - source.rect.center;
                            if (delta.sqrMagnitude > .001f) dir = new Vector3(delta.x, 0f, delta.y).normalized;
                        }
                        Vector3 end = target.landing;
                        float inset = Mathf.Min(target.rect.width / Mathf.Max(.001f, Mathf.Abs(dir.x)),
                            target.rect.height / Mathf.Max(.001f, Mathf.Abs(dir.z))) * .5f;
                        end -= dir * Mathf.Max(0f, inset - .35f);
                        Vector3 start = end - dir * distance - Vector3.up * rise;
                        if (source != null)
                        {
                            // Shift both endpoints along the approach to use the available runway.
                            Vector3 shift = source.box.ClosestPoint(start) - start;
                            if (shift.sqrMagnitude > .001f)
                            {
                                shift.y = 0f;
                                start += shift;
                                end += shift;
                            }
                        }
                        if (!target.box.bounds.Contains(end - Vector3.up * .001f) ||
                            !Supported(end, target.box) || !Supported(start, source?.box)) continue;
                        if (source == null && !Walkable(start)) continue;
                        if (source != null)
                        {
                            // An obstacle on a wide roof can separate its landing and launch edges.
                            Vector3 across = start - source.landing;
                            if (across.sqrMagnitude > .001f && physics.CapsuleCast(source.landing + low,
                                source.landing + high, radius, across.normalized, out _, across.magnitude,
                                solidMask, QueryTriggerInteraction.Ignore)) continue;
                        }
                        Vector3 previous = start;
                        int tick = 1;
                        for (; tick <= last; tick++)
                        {
                            Vector3 next = start + dir * arc[tick].x + Vector3.up * arc[tick].y;
                            Vector3 step = next - previous;
                            if (physics.CapsuleCast(previous + low, previous + high, radius, step.normalized,
                                out _, step.magnitude, solidMask, QueryTriggerInteraction.Ignore)) break;
                            previous = next;
                        }
                        if (tick <= last) continue;
                        target.from = source;
                        target.move = move.name;
                        target.landing = end;
                        return true;
                    }
                }
                return false;
            }

            bool Supported(Vector3 feet, BoxCollider expected) =>
                physics.Raycast(feet + Vector3.up * .08f, Vector3.down, out RaycastHit hit, .1f,
                    solidMask, QueryTriggerInteraction.Ignore) && hit.normal.y > .95f &&
                (expected == null || hit.collider == expected) && Clear(feet);

            var frontier = new Queue<Top>();
            foreach (Top t in tops)
            {
                if (!t.reached) t.reached = TryJump(null, t);
                if (t.reached) frontier.Enqueue(t);
            }
            while (frontier.Count > 0)
            {
                Top source = frontier.Dequeue();
                foreach (Top t in tops)
                {
                    if (t.reached || !TryJump(source, t)) continue;
                    t.reached = true;
                    frontier.Enqueue(t);
                }
            }

            int violations = 0;
            foreach (Top t in tops.Where(t => t.reached).OrderByDescending(t => t.y))
            {
                if (t.y <= 3.0f) continue;
                bool upstairs = UpstairsArea.Contains(new Vector2(t.landing.x, t.landing.z)) && t.y < 7f;
                if (upstairs) continue;
                violations++;
                var chain = new StringBuilder();
                for (Top s = t.from; s != null; s = s.from) chain.Append($" <- {s.move} onto {s.name} ({s.y:0.00} m at {s.rect.center.x:0},{s.rect.center.y:0})");
                problem($"{t.name} ({t.y:0.00} m, at {t.rect.center.x:0},{t.rect.center.y:0}) sampled via {t.move} at {Fmt(t.landing)}{chain}");
            }
            foreach (Top t in tops.Where(t => t.reached && (t.rect.xMax < 0f || t.rect.xMin > Layout.SizeX || t.rect.yMax < 0f || t.rect.yMin > Layout.SizeZ)))
                problem($"{t.name} is outside the map and can be reached");
            float highestUp = tops.Where(t => t.reached && UpstairsArea.Overlaps(t.rect)).Select(t => t.y).DefaultIfEmpty(0f).Max();
            float highestOut = tops.Where(t => t.reached && !UpstairsArea.Overlaps(t.rect)).Select(t => t.y).DefaultIfEmpty(0f).Max();
            report.AppendLine($"  {tops.Count} candidate tops; highest reachable: {highestOut:0.00} m outside the workshop, {highestUp:0.00} m at the workshop; {violations} too high");
        }

        private static float Gap(Rect a, Rect b)
        {
            float dx = Mathf.Max(0f, Mathf.Max(a.xMin - b.xMax, b.xMin - a.xMax));
            float dz = Mathf.Max(0f, Mathf.Max(a.yMin - b.yMax, b.yMin - a.yMax));
            return Mathf.Sqrt(dx * dx + dz * dz);
        }

        // ---------------------------------------------------------------- pictures

        [MenuItem("Capshots/Test Site 07/Capture Views")]
        public static void CaptureViews()
        {
            Directory.CreateDirectory(OutDir);
            Scene scene = OpenPreview(Builder.ScenePath);
            var temp = new List<UnityEngine.Object>();
            try
            {
                TestSiteRoutes.Install(scene);
                GameObject[] roots = scene.GetRootGameObjects();
                var camObject = new GameObject("Capture Camera");
                SceneManager.MoveGameObjectToScene(camObject, scene);
                Camera cam = camObject.AddComponent<Camera>();
                cam.scene = scene;
                cam.enabled = false;
                cam.nearClipPlane = 0.1f;
                cam.farClipPlane = 1500f;
                cam.clearFlags = CameraClearFlags.Skybox;
                temp.Add(camObject);

                // Plan view with the spawns, objectives and lanes marked
                var overlay = new GameObject("Overlay");
                SceneManager.MoveGameObjectToScene(overlay, scene);
                Material Unlit(Color c)
                {
                    var m = new Material(Shader.Find("Universal Render Pipeline/Unlit"));
                    m.SetColor("_BaseColor", c);
                    temp.Add(m);
                    return m;
                }
                Material blue = Unlit(new Color(0.25f, 0.55f, 1f)), red = Unlit(new Color(1f, 0.32f, 0.28f)), grey = Unlit(new Color(0.85f, 0.85f, 0.85f)), gold = Unlit(new Color(1f, 0.82f, 0.2f));
                void Disc(Vector3 at, float radius, Material m, float height = 0.2f)
                {
                    GameObject d = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
                    UnityEngine.Object.DestroyImmediate(d.GetComponent<Collider>());
                    d.transform.SetParent(overlay.transform, false);
                    d.transform.position = new Vector3(at.x, 30f, at.z);
                    d.transform.localScale = new Vector3(radius * 2f, height, radius * 2f);
                    d.GetComponent<MeshRenderer>().sharedMaterial = m;
                }
                void Label(string text, Vector3 at, float size, Color color)
                {
                    var go = new GameObject("Label " + text);
                    go.transform.SetParent(overlay.transform, false);
                    go.transform.position = new Vector3(at.x, 31f, at.z);
                    go.transform.rotation = Quaternion.Euler(90f, 0f, 0f);
                    TextMeshPro tmp = go.AddComponent<TextMeshPro>();
                    tmp.text = text;
                    tmp.fontSize = size * 12f;
                    tmp.fontStyle = FontStyles.Bold;
                    tmp.alignment = TextAlignmentOptions.Center;
                    tmp.color = color;
                    tmp.rectTransform.sizeDelta = new Vector2(60f, size * 2f);
                }
                foreach (SpawnSide s in FindAll<SpawnSide>(roots))
                    Disc(s.transform.position, 0.9f, s.freeForAllOnly ? grey : s.team == 0 ? blue : red);
                foreach (ObjectiveMarker o in FindAll<ObjectiveMarker>(roots))
                {
                    Disc(o.transform.position, o.radius, gold, 0.05f);
                    Label(o.label, o.transform.position, 3.2f, new Color(0.12f, 0.12f, 0.14f));
                }
                Label("WEST LANE", new Vector3(22f, 0, 58f), 2.2f, Color.white);
                Label("CENTRAL LANE", new Vector3(60f, 0, 31.5f), 2.2f, Color.white);
                Label("EAST LANE", new Vector3(100f, 0, 66f), 2.2f, Color.white);
                Label("TEAM A SPAWN", new Vector3(60f, 0, 1.6f), 1.8f, new Color(0.6f, 0.8f, 1f));
                Label("TEAM B SPAWN", new Vector3(60f, 0, 88.4f), 1.8f, new Color(1f, 0.7f, 0.66f));

                cam.orthographic = true;
                cam.orthographicSize = 47f;
                camObject.transform.SetPositionAndRotation(new Vector3(60f, 120f, 45f), Quaternion.Euler(90f, 0f, 0f));
                Shoot(cam, Path.Combine(OutDir, "overview.png"), 1600, 1200);
                overlay.SetActive(false);
                Shoot(cam, Path.Combine(OutDir, "plan.png"), 1600, 1200);
                cam.orthographic = false;

                foreach (var (name, from, to, fov) in Views)
                {
                    camObject.transform.SetPositionAndRotation(from, Quaternion.LookRotation(to - from));
                    cam.fieldOfView = fov;
                    Shoot(cam, Path.Combine(OutDir, name + ".png"), 1280, 720);
                }
                Debug.Log("Test Site 07: pictures in " + Path.GetFullPath(OutDir));
            }
            finally
            {
                foreach (UnityEngine.Object o in temp) if (o != null) UnityEngine.Object.DestroyImmediate(o);
                EditorSceneManager.ClosePreviewScene(scene);
            }
        }

        // Named views: from, look at, field of view
        private static readonly (string, Vector3, Vector3, float)[] Views =
        {
            ("hero", new Vector3(60f, 42f, -26f), new Vector3(60f, 0f, 44f), 55f),
            ("hero-north", new Vector3(30f, 38f, 112f), new Vector3(62f, 0f, 46f), 55f),
            ("spawn-a", new Vector3(60f, 1.7f, 7f), new Vector3(60f, 1.7f, 40f), 75f),
            ("courtyard", new Vector3(44f, 1.8f, 33.5f), new Vector3(70f, 1f, 52f), 75f),
            ("courtyard-high", new Vector3(36f, 14f, 30f), new Vector3(62f, 0f, 48f), 60f),
            ("diner-front", new Vector3(20f, 2.2f, 21f), new Vector3(23f, 3f, 36f), 70f),
            ("diner-inside", new Vector3(14f, 1.7f, 35f), new Vector3(30f, 1.2f, 46f), 80f),
            ("west-yards", new Vector3(4f, 3f, 3f), new Vector3(24f, 0.5f, 22f), 70f),
            ("workshop", new Vector3(118f, 6f, 68f), new Vector3(96f, 4f, 50f), 65f),
            ("workshop-up", new Vector3(88f, 6.2f, 41f), new Vector3(104f, 5f, 55f), 80f),
            ("workshop-ground", new Vector3(88f, 1.7f, 55f), new Vector3(104f, 1.5f, 42f), 80f),
            ("east-alley", new Vector3(113f, 1.7f, 28f), new Vector3(113f, 2f, 70f), 70f),
            ("garage", new Vector3(84f, 5f, 36f), new Vector3(100f, 2f, 21f), 65f),
            ("depot", new Vector3(36f, 5f, 54f), new Vector3(20f, 2f, 69f), 65f),
        };

        private static void Shoot(Camera cam, string file, int w, int h)
        {
            var rt = new RenderTexture(w, h, 24, GraphicsFormat.R8G8B8A8_SRGB) { antiAliasing = 4 };
            cam.targetTexture = rt;
            cam.aspect = (float)w / h;
            try
            {
                cam.Render();
                cam.Render();
                RenderTexture previous = RenderTexture.active;
                RenderTexture.active = rt;
                var tex = new Texture2D(w, h, TextureFormat.RGB24, false);
                tex.ReadPixels(new Rect(0, 0, w, h), 0, 0);
                tex.Apply();
                RenderTexture.active = previous;
                File.WriteAllBytes(file, tex.EncodeToPNG());
                UnityEngine.Object.DestroyImmediate(tex);
            }
            finally
            {
                cam.targetTexture = null;
                rt.Release();
                UnityEngine.Object.DestroyImmediate(rt);
            }
        }

        // ---------------------------------------------------------------- helpers

        private static Scene OpenPreview(string path)
        {
            MethodInfo open = typeof(EditorSceneManager).GetMethod("OpenPreviewScene", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static, null, new[] { typeof(string) }, null);
            if (open == null) throw new Exception("EditorSceneManager.OpenPreviewScene not available");
            return (Scene)open.Invoke(null, new object[] { path });
        }

        private static T Find<T>(GameObject[] roots) where T : Component
        {
            foreach (GameObject r in roots)
            {
                T found = r.GetComponentInChildren<T>(true);
                if (found != null) return found;
            }
            return null;
        }

        private static List<T> FindAll<T>(GameObject[] roots) where T : Component
        {
            var list = new List<T>();
            foreach (GameObject r in roots) list.AddRange(r.GetComponentsInChildren<T>(true));
            return list;
        }

        private static string PathOf(Transform t)
        {
            string s = t.name;
            for (int i = 0; i < 3 && t.parent != null; i++)
            {
                t = t.parent;
                s = t.name + "/" + s;
            }
            return s;
        }

        private static string Fmt(Vector3 v) => $"({v.x:0.0}, {v.y:0.0}, {v.z:0.0})";
    }
}
