using System.Collections.Generic;
using UnityEngine;
using UnityEngine.AI;

// The walkable areas of the map, for the bots to find their way around. Built from the map's
// colliders when a match with bots starts (on the host only, the only machine running bots), so no
// map scene needs a baked navigation mesh. The build runs in the background over a few frames;
// until it's ready, bots just head straight for their goal.
// Once built, jump links are added over ledges and gaps (BotNavigation.Links.cs). Walking-only
// queries (the default) leave them out.
public static partial class BotNavigation
{
    // The map's agent. The builder rounds the radius up to whole voxels and also rounds walls out to
    // the voxels they touch, so a radius the size of the player's capsule (0.5 m) took 0.6 m off each
    // side of a 1.5 m doorway, and up to another 0.2 m for the posts: about half the office doors
    // closed up on the mesh, and bots walked to the nearest spot outside the room and stood against
    // its wall. Two voxels clears them all and still keeps paths 0.4-0.6 m off the walls; the
    // capsule's last few centimetres just slide along them.
    private const float AgentRadius = 0.39f;
    private const float AgentHeight = 2f;
    // The player capsule's step (CharacterController.stepOffset, 0.3 m): anything higher is a ledge a
    // bot can't walk up, so the mesh mustn't join it
    private const float AgentClimb = 0.3f;
    private const float AgentSlope = 45f;
    private const float VoxelSize = 0.2f;
    // How far beyond the spawn points the map is searched for walkable ground
    private const float MapMargin = 120f;

    private static NavMeshDataInstance instance;
    private static AsyncOperation building;
    private static string builtScene;
    private static int agentTypeId;

    // What the mesh was built from, kept so it can be updated when scenery goes away (an Outbreak door opening)
    private static NavMeshData data;
    private static NavMeshBuildSettings builtSettings;
    private static Bounds builtBounds;
    private static List<NavMeshBuildSource> builtSources;
    private static readonly HashSet<Component> removed = new HashSet<Component>();
    private static AsyncOperation updating;

    // Ready once the first build is done. An update afterwards doesn't stop bots using the mesh: the
    // tiles it rebuilds swap in when they're finished.
    public static bool Ready => instance.valid && (building == null || building.isDone);

    // Starts building the map's navigation mesh, if it isn't built (or building) already
    public static void Build(Transform[] spawnPoints)
    {
        string scene = UnityEngine.SceneManagement.SceneManager.GetActiveScene().name;
        if (instance.valid && builtScene == scene) return;
        Clear();

        // Procedural maps and newly loaded scenes may have moved their colliders this frame.
        using var profile = new Unity.Profiling.ProfilerMarker("Capshots.Navigation.CollectAndSchedule").Auto();
        Physics.SyncTransforms();

        // Everything solid counts, apart from players, guns, hitboxes and purely cosmetic ragdolls.
        // Dynamic panes carve this permanent surface. Closed Outbreak doors remain build sources.
        int layers = ~((1 << Layers.LocalPlayer) | (1 << Layers.RemotePlayer) | (1 << Layers.Gun) |
                       (1 << Layers.LocalGun) | (1 << Layers.Hitbox) | (1 << Layers.Ragdoll) | (1 << 2) | (1 << 5));
        Bounds bounds = MapBounds(spawnPoints, layers);
        List<NavMeshBuildSource> sources = new List<NavMeshBuildSource>();
        NavMeshBuilder.CollectSources(bounds, layers, NavMeshCollectGeometry.PhysicsColliders, 0, new List<NavMeshBuildMarkup>(), sources);
        // Triggers (pickups, kill zones) aren't solid
        OfficeGlass glass = OfficeGlass.Instance;
        sources.RemoveAll(s => s.component is Collider c && (c.isTrigger || (glass != null && glass.IsPane(c))));
        if (glass != null) glass.PrepareNavigation();
        ReplaceUnreadableMeshes(sources);

        NavMeshBuildSettings settings = NavMesh.GetSettingsByID(0);
        settings.agentRadius = AgentRadius;
        settings.agentHeight = AgentHeight;
        settings.agentClimb = AgentClimb;
        settings.agentSlope = AgentSlope;
        settings.overrideVoxelSize = true;
        settings.voxelSize = VoxelSize;
        agentTypeId = settings.agentTypeID;

        data = new NavMeshData(settings.agentTypeID);
        instance = NavMesh.AddNavMeshData(data);
        building = NavMeshBuilder.UpdateNavMeshDataAsync(data, settings, sources, bounds);
        builtScene = scene;
        builtSettings = settings;
        builtBounds = bounds;
        builtSources = sources;
    }

    // Something solid is gone (an Outbreak door opened): the mesh is updated to walk through where it
    // was. Batched: Tick starts one update for everything removed since the last one.
    public static void RemoveObstacle(Component solid)
    {
        if (builtSources == null || solid == null) return;
        removed.Add(solid);
    }

    // Host, once a tick: starts an update for removed scenery, when no build or update is running.
    // Only the tiles whose sources changed are rebuilt, so it's quick.
    public static void Tick()
    {
        GenerateLinksStep();
        if (removed.Count == 0 || !instance.valid || data == null) return;
        if ((building != null && !building.isDone) || (updating != null && !updating.isDone)) return;
        builtSources.RemoveAll(s => s.component != null && removed.Contains(s.component));
        removed.Clear();
        updating = NavMeshBuilder.UpdateNavMeshDataAsync(data, builtSettings, builtSources, builtBounds);
    }

    // Outside the editor, the builder can't read a mesh collider's mesh unless the model was imported
    // with Read/Write enabled, and silently leaves it out. Those become boxes the size of the mesh
    // instead, so they still count as solid (rougher, but better than walking through them).
    private static void ReplaceUnreadableMeshes(List<NavMeshBuildSource> sources)
    {
        for (int i = 0; i < sources.Count; i++)
        {
            if (!(sources[i].component is MeshCollider mc) || mc.sharedMesh == null || mc.sharedMesh.isReadable) continue;

            Bounds local = mc.sharedMesh.bounds;
            NavMeshBuildSource box = new NavMeshBuildSource
            {
                shape = NavMeshBuildSourceShape.Box,
                transform = mc.transform.localToWorldMatrix * Matrix4x4.Translate(local.center),
                size = local.size,
                area = sources[i].area,
            };
            sources[i] = box;
        }
    }

    public static void Clear()
    {
        ClearLinks();
        if (instance.valid) instance.Remove();
        if (data != null)
        {
            if ((building != null && !building.isDone) || (updating != null && !updating.isDone))
                NavMeshBuilder.Cancel(data);
            Object.Destroy(data);
        }
        instance = default;
        building = null;
        updating = null;
        builtScene = null;
        data = null;
        builtSources = null;
        removed.Clear();
    }

    // The spawn points' area, widened by a margin and cut down to the solid things actually there
    private static Bounds MapBounds(Transform[] spawnPoints, int layers)
    {
        Bounds area = new Bounds(Vector3.zero, Vector3.one * MapMargin * 2f);
        bool first = true;
        if (spawnPoints != null)
        {
            foreach (Transform point in spawnPoints)
            {
                if (point == null) continue;
                if (first) { area = new Bounds(point.position, Vector3.zero); first = false; }
                else area.Encapsulate(point.position);
            }
        }
        area.Expand(new Vector3(MapMargin * 2f, 80f, MapMargin * 2f));

        Bounds solid = new Bounds(area.center, Vector3.zero);
        bool any = false;
        foreach (Collider c in Object.FindObjectsByType<Collider>(FindObjectsSortMode.None))
        {
            if (c.isTrigger || !c.enabled || (layers & (1 << c.gameObject.layer)) == 0 || !area.Intersects(c.bounds)) continue;
            if (!any) { solid = c.bounds; any = true; }
            else solid.Encapsulate(c.bounds);
        }
        if (!any) return area;

        // Only the part of the solid things inside the area around the spawn points
        Vector3 min = Vector3.Max(solid.min, area.min);
        Vector3 max = Vector3.Min(solid.max, area.max);
        Bounds result = new Bounds();
        result.SetMinMax(min - Vector3.one, max + Vector3.one);
        return result;
    }

    // The point on the walkable area nearest to a position, if there is one close by
    public static bool Snap(Vector3 position, float maxDistance, out Vector3 snapped)
    {
        snapped = position;
        if (!Ready) return false;
        NavMeshQueryFilter filter = new NavMeshQueryFilter { agentTypeID = agentTypeId, areaMask = NavMesh.AllAreas };
        if (!NavMesh.SamplePosition(position, out NavMeshHit hit, maxDistance, filter)) return false;
        snapped = hit.position;
        return true;
    }

    // Authored spawn and objective anchors describe a specific deck. Sample close to that
    // surface, never accept a neighbouring floor merely because it is inside a 3D radius.
    public static bool SnapOnDeck(Vector3 floor, float maxDistance, float verticalTolerance, out Vector3 snapped)
    {
        snapped = floor;
        if (Snap(floor, maxDistance, out Vector3 candidate) && Mathf.Abs(candidate.y - floor.y) <= verticalTolerance)
        {
            snapped = candidate;
            return true;
        }
        // A single 3D nearest-point query can prefer a shelf/ledge over the authored floor.
        // Probe laterally with small sample radii, still enforcing the original deck and distance.
        float best = maxDistance * maxDistance;
        bool found = false;
        for (int ring = 1; ring <= 2; ring++)
        {
            float radius = maxDistance * ring / 2f;
            for (int i = 0; i < 8; i++)
            {
                float angle = i * Mathf.PI / 4f;
                Vector3 probe = floor + new Vector3(Mathf.Cos(angle) * radius, 0f, Mathf.Sin(angle) * radius);
                if (!Snap(probe, Mathf.Min(0.5f, maxDistance), out candidate) || Mathf.Abs(candidate.y - floor.y) > verticalTolerance) continue;
                float distance = (candidate - floor).sqrMagnitude;
                if (distance > best) continue;
                best = distance; snapped = candidate; found = true;
            }
        }
        return found;
    }

    // Unity navigation queries run synchronously on the main thread. Only immediately
    // consumed queries use shared storage. Each moving actor retains its own route.
    private static Vector3[] queryCorners = new Vector3[32];
    private static readonly Unity.Profiling.ProfilerMarker PathMarker =
        new Unity.Profiling.ProfilerMarker("Capshots.Navigation.Path");

    internal static int ReadCorners(NavMeshPath path, ref Vector3[] buffer)
    {
        buffer ??= new Vector3[16];
        int count = path.GetCornersNonAlloc(buffer);
        if (count < buffer.Length) return count;
        // A full result might be truncated. Read the complete route once and keep spare room.
        Vector3[] full = path.corners;
        buffer = new Vector3[full.Length + 8];
        System.Array.Copy(full, buffer, full.Length);
        return full.Length;
    }

    internal static bool PathDistance(Vector3 from, Vector3 to, NavMeshPath path, out float length)
    {
        length = 0f;
        if (!Calculate(from, to, path) || path.status != NavMeshPathStatus.PathComplete) return false;
        int count = ReadCorners(path, ref queryCorners);
        for (int i = 1; i < count; i++) length += Vector3.Distance(queryCorners[i - 1], queryCorners[i]);
        return count > 0;
    }

    // A walkable path between two points (each snapped onto the walkable area first), as corners.
    // False if there's no navigation mesh yet or no way there. complete is false when there's no way
    // all the way there and the path only leads as close as the walkable area gets. With jumps, the
    // path may also take the jump links (BotNavigation.Links.cs): only for a bot that jumps them; with
    // pads false, not the launch pads' links up (a Golden Cap carrier, whom they don't launch).
    public static bool FindPath(Vector3 from, Vector3 to, NavMeshPath path, out bool complete, bool jumps = false, bool pads = true)
    {
        complete = false;
        if (!Calculate(from, to, path, !jumps ? WalkMask : pads ? NavMesh.AllAreas : NoPadMask) || path.GetCornersNonAlloc(queryCorners) == 0) return false;
        complete = path.status == NavMeshPathStatus.PathComplete;
        return true;
    }

    private static bool Calculate(Vector3 from, Vector3 to, NavMeshPath path, int areaMask = WalkMask)
    {
        using var sample = PathMarker.Auto();
        if (!Ready) return false;
        if (!Snap(from, 3f, out Vector3 start)) return false;
        if (!Snap(to, 4f, out Vector3 end)) return false;

        NavMeshQueryFilter filter = new NavMeshQueryFilter { agentTypeID = agentTypeId, areaMask = areaMask };
        return NavMesh.CalculatePath(start, end, filter, path) && path.status != NavMeshPathStatus.PathInvalid;
    }

    // Both inputs are already snapped to the intended decks. Do not re-snap to another floor.
    public static bool ConnectedOnMesh(Vector3 a, Vector3 b, NavMeshPath path)
    {
        if (!Ready) return false;
        var filter = new NavMeshQueryFilter { agentTypeID = agentTypeId, areaMask = WalkMask };
        if (!NavMesh.CalculatePath(a, b, filter, path) || path.status != NavMeshPathStatus.PathComplete) return false;
        int count = ReadCorners(path, ref queryCorners);
        return count > 0 && (queryCorners[count - 1] - b).sqrMagnitude < 0.36f;
    }

    // The centre of a capture ring can sit on a disconnected island under a structure.
    // Keep the preferred spread if reachable, then check the rest of the playable ring.
    public static bool TryCaptureGoal(Vector3 feet, Vector3 centre, float radius, Vector2 spread,
        NavMeshPath scratch, out Vector3 goal)
    {
        goal = centre;
        if (!Snap(feet, 2f, out Vector3 start)) return false;
        for (int i = -2; i < 16; i++)
        {
            Vector3 probe = centre;
            if (i == -2) probe += new Vector3(spread.x, 0f, spread.y);
            else if (i >= 0)
            {
                float angle = i * Mathf.PI / 4f;
                float distance = radius * (i < 8 ? 0.85f : 0.5f);
                probe += new Vector3(Mathf.Cos(angle), 0f, Mathf.Sin(angle)) * distance;
            }
            if (!SnapOnDeck(probe, 0.85f, 0.65f, out Vector3 candidate) ||
                (candidate - centre).sqrMagnitude > radius * radius ||
                !ConnectedOnMesh(start, candidate, scratch)) continue;
            goal = candidate;
            return true;
        }
        return false;
    }

    // Whether a bot can walk straight from one point to another without leaving the walkable area
    // (used to check a sidestep doesn't go off a ledge). True when there's no navigation mesh yet.
    public static bool CanWalkStraight(Vector3 from, Vector3 to)
    {
        if (!Ready) return true;
        if (!Snap(from, 3f, out Vector3 start)) return true;
        return ClearFromSnapped(start, to);
    }

    // CanWalkStraight from a start already snapped onto the mesh (Snap), for callers that check
    // several directions from the same spot
    public static bool ClearFromSnapped(Vector3 start, Vector3 to)
    {
        NavMeshQueryFilter filter = new NavMeshQueryFilter { agentTypeID = agentTypeId, areaMask = NavMesh.AllAreas };
        return !NavMesh.Raycast(start, to, out NavMeshHit _, filter);
    }

    // The mesh preserves narrow doorways. Only shortcut a path when a standing body
    // can sweep the segment too. Leave the bottom step clear for shallow stairs.
    internal static bool ClearBodyTravel(Vector3 feet, Vector3 target)
    {
        Vector3 delta = target - feet;
        float distance = delta.magnitude;
        if (distance < .01f) return true;
        const float radius = .49f;
        return !Physics.CapsuleCast(feet + Vector3.up * (AgentClimb + radius),
            feet + Vector3.up * (AgentHeight - radius), radius, delta / distance, distance,
            Player.WorldMask, QueryTriggerInteraction.Ignore);
    }

    // A random walkable point, for a bot with nothing better to do
    public static bool RandomPoint(Vector3 near, float radius, out Vector3 point)
    {
        for (int i = 0; i < 8; i++)
        {
            Vector2 offset = Random.insideUnitCircle * radius;
            if (Snap(near + new Vector3(offset.x, 0f, offset.y), 6f, out point)) return true;
        }
        point = near;
        return false;
    }
}
