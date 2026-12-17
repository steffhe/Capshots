using System.Collections.Generic;
using UnityEngine;

// Orbit (the Map 2 scene): its scene holds only seven spawn points with no team sides and no
// capture points. On every peer, in Spawned (once the scene's colliders are all live, before
// Domination reads its markers and before bots build navigation), this adds team-side spawn points
// and, in Domination, A, B and C at authored targets, each snapped to the nearest clear
// ground-level floor. Only fixed scenery counts (no bodies, rigidbodies or glass), so every machine,
// including a new host after migration, gets the same points. Nothing here is networked.
public partial class Manager
{
    // World x/z targets, roughly turned round the arena's middle so each side gets the same.
    // Team 0 holds the south-west (Cap Heist base A), team 1 the north-east (base B).
    private static readonly Vector2[] OrbitTeam0Spawns =
    {
        new Vector2(-24f, -6f), new Vector2(-8f, -8f), new Vector2(6f, -8f),
        new Vector2(20f, -6f), new Vector2(-25f, 4f),
        // Allow for base A moving north during its floor search, and mirror the margin at B.
        new Vector2(-10.5f, 13.5f),
    };
    private static readonly Vector2 OrbitMiddle = new Vector2(8.65f, 25f);
    internal static readonly Vector2[] OrbitPoints = { new Vector2(-4f, 6f), new Vector2(6f, 28f), new Vector2(21.3f, 44f) };
    private const float OrbitSpawnSpacing = 6f;

    private bool orbitLayoutInstalled;

    private void InstallOrbitLayout()
    {
        if (orbitLayoutInstalled || gameObject.scene.name != "Map 2" || spawnPoints == null || spawnPoints.Length == 0 || spawnPoints[0] == null) return;
        orbitLayoutInstalled = true;
        Physics.SyncTransforms();
        Transform group = spawnPoints[0].parent;

        // The authored objective anchors (PreferredCapSites) and capture points stay clear of every
        // added spawn. Capture points exist only in Domination: cap modes also read ObjectiveMarkers.
        var keepClear = new List<Vector3>();
        if (PreferredCapSites(out Vector3 a, out Vector3 middle, out Vector3 b)) keepClear.AddRange(new[] { a, middle, b });
        for (int i = 0; i < OrbitPoints.Length && IsDomination; i++)
        {
            Vector3 near = new Vector3(OrbitPoints[i].x, 1f, OrbitPoints[i].y);
            // A flat ring of floor around the target, else just clear floor where a drone fits
            if (!FindPointFloor(near, out Vector3 floor, true) && !OrbitSceneryFloor(near - Vector3.up, out floor))
            {
                floor = near - Vector3.up;
                Debug.LogWarning("Orbit: no clear floor for capture point " + DominationRules.Letter(i) + "; using its target");
            }
            var go = new GameObject("Capture Point " + DominationRules.Letter(i));
            go.transform.SetParent(group, true);
            go.transform.position = floor;
            ObjectiveMarker marker = go.AddComponent<ObjectiveMarker>();
            marker.label = DominationRules.Letter(i);
            marker.radius = DominationRules.DefaultRadius;
            keepClear.Add(floor);
        }

        // The scene's own points: the one nearest base A is team 0's, the one nearest base B team
        // 1's; the rest stay open to both (they're about as far from either base)
        var points = new List<Transform>(spawnPoints);
        Transform nearA = null, nearB = null;
        foreach (Transform point in spawnPoints)
        {
            if (point == null) continue;
            if (nearA == null || (point.position - a).sqrMagnitude < (nearA.position - a).sqrMagnitude) nearA = point;
            if (nearB == null || (point.position - b).sqrMagnitude < (nearB.position - b).sqrMagnitude) nearB = point;
        }
        if (nearA != null && nearA != nearB)
        {
            if (nearA.GetComponent<SpawnSide>() == null) nearA.gameObject.AddComponent<SpawnSide>().team = 0;
            if (nearB.GetComponent<SpawnSide>() == null) nearB.gameObject.AddComponent<SpawnSide>().team = 1;
        }
        int added = 0;
        for (int team = 0; team < 2; team++)
        {
            foreach (Vector2 target in OrbitTeam0Spawns)
            {
                // Team 1's targets are team 0's turned round the middle
                Vector2 at = team == 0 ? target : OrbitMiddle * 2f - target;
                if (!OrbitSceneryFloor(new Vector3(at.x, 0f, at.y), out Vector3 floor) || !OrbitSpawnClear(floor, points, keepClear)) continue;
                Vector3 position = floor + Vector3.up;
                Vector3 look = new Vector3(OrbitMiddle.x, position.y, OrbitMiddle.y) - position;
                var go = new GameObject("Spawn Point (orbit " + team + "." + added + ")");
                go.transform.SetParent(group, true);
                go.transform.SetPositionAndRotation(position, Quaternion.LookRotation(look.sqrMagnitude > .01f ? look : Vector3.forward));
                go.AddComponent<SpawnSide>().team = team;
                points.Add(go.transform);
                added++;
            }
        }
        spawnPoints = points.ToArray();
        spawnSides = null;
        if (added < OrbitTeam0Spawns.Length * 2) Debug.LogWarning($"Orbit: placed {added} of {OrbitTeam0Spawns.Length * 2} extra spawn points");
    }

    // Ground-level floor (within half a metre of y 0) near a target with room for a drone, judged on
    // fixed scenery only, like Domination's FindPointFloor
    private bool OrbitSceneryFloor(Vector3 target, out Vector3 floor)
    {
        foreach (Vector3 offset in DominationRules.SearchOffsets(1.25f, 3))
        {
            Vector3 at = target + offset;
            if (!Physics.Raycast(at + Vector3.up * .65f, Vector3.down, out RaycastHit hit, 1.35f, PointFloorMask, QueryTriggerInteraction.Ignore) ||
                hit.normal.y < .85f || Mathf.Abs(hit.point.y - target.y) > .5f || hit.point.y <= killHeight + 2f) continue;
            if (Blocked(Physics.OverlapCapsuleNonAlloc(hit.point + Vector3.up * .55f, hit.point + Vector3.up * 1.5f, .5f,
                pointOverlaps, PointFloorMask, QueryTriggerInteraction.Ignore))) continue;
            floor = hit.point;
            return true;
        }
        floor = target;
        return false;
    }

    private static bool OrbitSpawnClear(Vector3 floor, List<Transform> points, List<Vector3> keepClear)
    {
        foreach (Transform point in points)
        {
            if (point == null) continue;
            Vector3 d = point.position - floor;
            d.y = 0f;
            if (d.sqrMagnitude < OrbitSpawnSpacing * OrbitSpawnSpacing) return false;
        }
        foreach (Vector3 anchor in keepClear)
        {
            Vector3 d = anchor - floor;
            d.y = 0f;
            if (d.sqrMagnitude < OrbitSpawnSpacing * OrbitSpawnSpacing) return false;
        }
        return true;
    }
}
