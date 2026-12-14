// Offline Fusion matches with real scene generation, collision and bot navigation.
using System;
using System.Collections;
using Fusion;
using NUnit.Framework;
using Assert = NUnit.Framework.Assert;
using UnityEngine;
using UnityEngine.AI;
using UnityEngine.TestTools;

public partial class NetworkSmokeTests
{
    // Reaching results normally writes the current user's profile. Keep offline tests ephemeral.
#if UNITY_EDITOR
    private static readonly System.Reflection.PropertyInfo Suppression =
        Type.GetType("Data, Assembly-CSharp", true).GetProperty("SuppressTestProfileWrites", Any);
    private static readonly System.Reflection.FieldInfo Profile =
        Type.GetType("Launcher, Assembly-CSharp", true).GetField("myProfile", Any);
    private object originalProfile;

    [SetUp]
    public void UseTemporaryProfile()
    {
        originalProfile = Profile.GetValue(null);
        Profile.SetValue(null, Activator.CreateInstance(Profile.FieldType));
        Suppression.SetValue(null, true);
    }

    [TearDown]
    public void RestoreProfile()
    {
        Profile.SetValue(null, originalProfile);
        Suppression.SetValue(null, false);
    }
#endif

    private static readonly Type Navigation = Type.GetType("BotNavigation, Assembly-CSharp", true);
    private static readonly string[] Arenas = { "Map 2", "Downtown", "Prototype", "Office", "Test Site 07" };
    private static readonly int[] CompetitiveModes = { 0, 1, 2, 3, 4, 5, 7, 8 };

    private static IEnumerator WaitForNavigation()
    {
        yield return Wait(() => (bool)Navigation.GetProperty("Ready", Any).GetValue(null), 45f, "bot navigation");
        Physics.SyncTransforms();
    }

    private static Vector3 Walkable(Vector3 floor, string label, float reach = 1.5f)
    {
        object[] args = { floor, reach, 0.65f, Vector3.zero };
        Assert.IsTrue((bool)Navigation.GetMethod("SnapOnDeck", Any).Invoke(null, args),
            $"{label} has no walkable surface on its deck at {floor}");
        return (Vector3)args[3];
    }

    private static void Route(Vector3 start, Vector3 end, string label)
    {
        var args = new object[] { start, end, new NavMeshPath() };
        Assert.IsTrue((bool)Navigation.GetMethod("ConnectedOnMesh", Any).Invoke(null, args),
            $"{label} has no complete bot path from {start} to {end}");
    }

    private static Vector3 CheckSpawn(Transform spawn, string label)
    {
        Assert.IsTrue(spawn != null, label + " missing spawn");
        int mask = (int)ManagerType.GetProperty("PointFloorMask", Any).GetValue(null);
        Vector3 centre = spawn.position;
        Assert.IsTrue(Physics.Raycast(centre + Vector3.up * 0.2f, Vector3.down, out var hit, 3f,
            mask, QueryTriggerInteraction.Ignore), $"{label} missing floor under {centre}");
        Assert.Greater(hit.point.y, (float)Field(Manager, "killHeight") + 2f, label);
        Assert.Greater(hit.normal.y, 0.7f, label);
        Assert.IsFalse(Physics.CheckCapsule(hit.point + Vector3.up * 0.55f, hit.point + Vector3.up * 1.45f,
            0.4f, mask, QueryTriggerInteraction.Ignore), $"{label} blocked spawn at {centre}");
        return hit.point;
    }

    private static Transform[] SceneSpawns(string map)
    {
        Assert.IsTrue((GameObject)Field(Manager, "mapcam") != null, map + " missing map camera");
        Transform[] spawns = (Transform[])Field(Manager, "spawnPoints");
        Assert.IsNotNull(spawns, map);
        Assert.GreaterOrEqual(spawns.Length, 2, map);
        return spawns;
    }

    [UnityTest]
    public IEnumerator ArenaSpawnsBasesAndPickupPaths([ValueSource(nameof(Arenas))] string map)
    {
        var options = FreeForAll(1);
        options["mode"] = 8;
        options["mapname"] = map;
        yield return StartPractice(options, map);
        yield return WaitForPlaying();
        yield return WaitForNavigation();
        yield return Wait(() => (bool)(NetworkBool)Get(Manager, "CapObjectivesReady"), 25f, map + " bases");
        Assert.IsFalse((bool)Field(Manager, "objectiveFallback"), map + " used emergency bases");
        var homes = (NetworkArray<Vector3>)Get(Manager, "ObjectiveHomes");
        Vector3 start = Walkable(homes[0] - Vector3.up * 0.4f, map);
        Assert.GreaterOrEqual(Vector3.Distance(homes[0], homes[1]), 6f, map);
        Route(start, Walkable(homes[1] - Vector3.up * 0.4f, map), map);
        int index = 0;
        foreach (Transform spawn in SceneSpawns(map))
        {
            string label = $"{map} spawn {index++}";
            Vector3 floor = CheckSpawn(spawn, label);
            Route(start, Walkable(floor, label), label);
            foreach (Vector3 direction in new[] { Vector3.forward, Vector3.back, Vector3.left, Vector3.right })
            {
                var args = new object[] { floor + Vector3.up * 0.4f, direction };
                var cap = (Vector3)ManagerType.GetMethod("CapLanding", Any).Invoke(Manager, args);
                Route(start, Walkable(cap - Vector3.up * 0.4f, label + " pickup"), label);
            }
        }
    }

    [UnityTest]
    public IEnumerator DominationRoutes([ValueSource(nameof(Arenas))] string map)
    {
        var options = FreeForAll(1);
        options["mode"] = 5;
        options["mapname"] = map;
        yield return StartPractice(options, map);
        yield return WaitForPlaying();
        yield return WaitForNavigation();
        Vector3 start = Walkable(CheckSpawn(SceneSpawns(map)[0], map), map);
        var points = (IList)Field(Manager, "points");
        Assert.AreEqual(3, points.Count, map);
        foreach (object point in points)
        {
            var centre = (Vector3)Field(point, "position");
            float radius = (float)Field(point, "radius");
            Assert.Greater(radius, 0f);
            Route(start, Walkable(centre, map, 1.5f), map + " control point centre");
            object[] args = { start, centre, radius, Vector2.right * (radius * 0.6f), new NavMeshPath(), Vector3.zero };
            Assert.IsTrue((bool)Navigation.GetMethod("TryCaptureGoal", Any).Invoke(null, args),
                $"{map} has no reachable capture position inside the ring at {centre}");
            Vector3 destination = (Vector3)args[5];
            Route(start, destination, map + " control point");
            Assert.IsTrue((bool)ManagerType.GetMethod("OnPoint", Any).Invoke(Manager,
                new object[] { points.IndexOf(point), destination + Vector3.up }), map + " bot can score here");
        }
    }

    [UnityTest]
    public IEnumerator CompetitiveClockReachesResults([ValueSource(nameof(CompetitiveModes))] int mode)
    {
        var options = FreeForAll(1);
        options["mode"] = mode;
        options["matchlength"] = 5;
        options["killcount"] = 0;
        yield return StartPractice(options, "Test Site 07");
        yield return WaitForPlaying();
        Assert.AreEqual(mode, Convert.ToInt32(Field(Manager, "mode")));
        if (mode == 7)
        {
            yield return WaitForNavigation();
            yield return Wait(() => (bool)(NetworkBool)Get(Manager, "CapObjectivesReady"), 20f, "Golden Cap");
            var homes = (NetworkArray<Vector3>)Get(Manager, "ObjectiveHomes");
            Route(Walkable(CheckSpawn(SceneSpawns("Test Site 07")[0], "start"), "start"),
                Walkable(homes[0] - Vector3.up * 0.4f, "Golden Cap"), "Golden Cap");
        }
        yield return Wait(() => (bool)Get(Manager, "MatchOver"), 25f, $"mode {mode} completion");
        Assert.AreEqual("Ending", Get(Manager, "State").ToString());
        Assert.IsTrue(((TickTimer)Get(Manager, "ResultsDeadline")).IsRunning);
    }

    [UnityTest]
    public IEnumerator RangeSpawns()
    {
        var options = FreeForAll(1);
        options["mapname"] = "Shooting Range";
        yield return StartPractice(options, "Shooting Range");
        Physics.SyncTransforms();
        Assert.IsTrue((bool)Get(Manager, "InRange"));
        CheckSpawn((Transform)Field(Manager, "shooterSpawn"), "firing line");
        CheckSpawn((Transform)Field(Manager, "targetSpawn"), "target");
    }

    [UnityTest]
    public IEnumerator ContainmentSpawnsAndSurvivalEnd()
    {
        var options = Outbreak();
        options["mapname"] = "Containment 09";
        yield return StartPractice(options, "Containment 09");
        yield return WaitForPlaying();
        yield return WaitForNavigation();
        foreach (var spawn in SceneSpawns("Containment 09"))
            Walkable(CheckSpawn(spawn, "Containment 09"), "survivor", 2f);
        var entries = (IList)Field(Manager, "coopInfectedSpawns");
        Assert.Greater(entries.Count, 0);
        foreach (object entry in entries)
        {
            var marker = (Transform)Field(entry, "point");
            Assert.IsTrue(marker != null);
            object[] args = { marker, Vector3.zero };
            Assert.IsTrue((bool)ManagerType.GetMethod("TrySpawnGround", Any).Invoke(Manager, args),
                $"infected spawn {marker.name} at {marker.position}");
        }
        var phase = ManagerType.GetProperty("OutbreakPhase", Any);
        phase.SetValue(Manager, Enum.Parse(phase.PropertyType, "Defeat"));
        yield return Wait(() => (bool)Get(Manager, "MatchOver"), 15f, "Outbreak defeat results");
        Assert.AreEqual("Ending", Get(Manager, "State").ToString());
    }
}
