using System.Collections.Generic;
using UnityEngine;

// Orbit (the Map 2 scene): its scene holds only seven spawn points with no team sides and no
// capture points. On every peer, in Spawned (once the scene's colliders are all live, before
// Domination reads its markers and before bots build navigation), this adds team-side spawn points
// and Domination's A, B and C at authored targets, each snapped to the nearest clear ground-level
// floor with the same scenery checks objectives use. Same scene, same checks: every machine,
// including a new host after migration, gets the same points. Nothing here is networked.
public partial class Manager
{
    // World x/z targets, roughly turned round the arena's middle so each side gets the same.
    // Team 0 holds the south-west (Cap Heist base A), team 1 the north-east (base B).
    private static readonly Vector2[] OrbitTeam0Spawns =
    {
        new Vector2(-24f, -6f), new Vector2(-8f, -8f), new Vector2(6f, -8f),
        new Vector2(20f, -6f), new Vector2(-25f, 4f), new Vector2(-14f, 10f),
    };
    private static readonly Vector2 OrbitMiddle = new Vector2(8.65f, 25f);
    private static readonly Vector2[] OrbitPoints = { new Vector2(-4f, 6f), new Vector2(6f, 28f), new Vector2(21.3f, 44f) };
    private const float OrbitSpawnSpacing = 6f;

    private bool orbitLayoutInstalled;

    private void InstallOrbitLayout()
    {
        if (orbitLayoutInstalled || gameObject.scene.name != "Map 2" || spawnPoints == null || spawnPoints.Length == 0 || spawnPoints[0] == null) return;
        orbitLayoutInstalled = true;
        Physics.SyncTransforms();
        Transform group = spawnPoints[0].parent;

        // Objective anchors (PreferredCapSites) and capture points stay clear of every spawn
        var keepClear = new List<Vector3>();
        if (PreferredCapSites(out Vector3 a, out Vector3 middle, out Vector3 b)) keepClear.AddRange(new[] { a, middle, b });
        for (int i = 0; i < OrbitPoints.Length; i++)
        {
            Vector3 near = new Vector3(OrbitPoints[i].x, 1f, OrbitPoints[i].y);
            if (!FindPointFloor(near, out Vector3 floor, true)) continue;
            var go = new GameObject("Capture Point " + DominationRules.Letter(i));
            go.transform.SetParent(group, true);
            go.transform.position = floor;
            ObjectiveMarker marker = go.AddComponent<ObjectiveMarker>();
            marker.label = DominationRules.Letter(i);
            marker.radius = DominationRules.DefaultRadius;
            keepClear.Add(floor);
        }

        // The scene's own points: the far south-west one is team 0's, the far north-east one team
        // 1's; the rest stay open to both (they're about as far from either base)
        var points = new List<Transform>(spawnPoints);
        foreach (Transform point in spawnPoints)
        {
            if (point == null || point.GetComponent<SpawnSide>() != null) continue;
            float bias = Vector3.Distance(point.position, b) - Vector3.Distance(point.position, a);
            if (Mathf.Abs(bias) > 30f) point.gameObject.AddComponent<SpawnSide>().team = bias > 0f ? 0 : 1;
        }
        int added = 0;
        for (int team = 0; team < 2; team++)
        {
            foreach (Vector2 target in OrbitTeam0Spawns)
            {
                // Team 1's targets are team 0's turned round the middle
                Vector2 at = team == 0 ? target : OrbitMiddle * 2f - target;
                if (!TryObjectiveFloor(new Vector3(at.x, 0f, at.y), out Vector3 floor, false) || !OrbitSpawnClear(floor, points, keepClear)) continue;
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
