using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;
using Object = UnityEngine.Object;

public class OfficeGlassPerformanceTests
{
    private const BindingFlags Any = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance;
    private static Type GlassType => Type.GetType("OfficeGlass, Assembly-CSharp", true);

    [UnityTest]
    public IEnumerator PaneTransitionsKeepVertexBuffersAndUpdateOnlyAffectedIndices()
    {
        var root = new GameObject("Glass performance test");
        var material = new Material(Shader.Find("Universal Render Pipeline/Lit"));
        try
        {
            Component glass = root.AddComponent(GlassType);
            var data = new List<OfficeMapData.Pane>
            {
                new OfficeMapData.Pane { center = new Vector3(2f, 1.5f, 2f), size = new Vector3(2f, 3f, 0.04f), frostY = 1.5f, frostHeight = 0.5f },
                new OfficeMapData.Pane { center = new Vector3(5f, 1.5f, 2f), size = new Vector3(2f, 3f, 0.04f), frostY = 1.5f, frostHeight = 0.5f },
            };
            GlassType.GetMethod("Build", Any).Invoke(glass, new object[] { data, material, material, 0, 0f });
            Mesh intact = FindMesh(root, "Glass");
            Mesh cracked = FindMesh(root, "Cracked Glass");
            Mesh frost = FindMesh(root, "Frosted Glass");
            int vertexCount = intact.vertexCount;
            Vector3[] vertices = intact.vertices;
            Bounds bounds = intact.bounds;
            uint initial = intact.GetIndexCount(0);
            uint initialFrost = frost.GetIndexCount(0);
            Assert.Greater(initial, 0u);
            Assert.Greater(initialFrost, 0u);
            Assert.AreEqual(0u, cracked.GetIndexCount(0));
            var setState = GlassType.GetMethod("SetState", Any);
            var rebuild = GlassType.GetMethod("RebuildDirty", Any);
            var colliderOf = GlassType.GetMethod("ColliderOf", Any);
            Collider pane = (Collider)colliderOf.Invoke(glass, new object[] { 0 });

            setState.Invoke(glass, new object[] { 0, 1, false });
            rebuild.Invoke(glass, null);
            Assert.IsTrue(pane.enabled);
            Assert.AreEqual(initial / 2, intact.GetIndexCount(0));
            Assert.AreEqual(initial / 2, cracked.GetIndexCount(0));
            Assert.AreEqual(initialFrost, frost.GetIndexCount(0));

            setState.Invoke(glass, new object[] { 0, 2, false });
            rebuild.Invoke(glass, null);
            Assert.IsFalse(pane.enabled);
            Assert.AreEqual(initial / 2, intact.GetIndexCount(0));
            Assert.AreEqual(0u, cracked.GetIndexCount(0));
            Assert.AreEqual(initialFrost / 2, frost.GetIndexCount(0));
            Assert.AreEqual(vertexCount, intact.vertexCount);
            CollectionAssert.AreEqual(vertices, intact.vertices);
            Assert.AreEqual(bounds, intact.bounds);

            // Late-join sync and reset paths must also restore indices without regenerating vertices.
            setState.Invoke(glass, new object[] { 0, 0, false });
            rebuild.Invoke(glass, null);
            Assert.IsTrue(pane.enabled);
            Assert.AreEqual(initial, intact.GetIndexCount(0));
            Assert.AreEqual(initialFrost, frost.GetIndexCount(0));
            Assert.AreEqual(0, (int)GlassType.GetField("activeShards", Any).GetValue(glass));
            yield return null;
        }
        finally
        {
            Object.Destroy(root);
            Object.Destroy(material);
        }
    }

    [UnityTest]
    public IEnumerator ShardRingKeepsFixedCapacityUnderBurstDestruction()
    {
        var root = new GameObject("Glass shard ring test");
        try
        {
            Component glass = root.AddComponent(GlassType);
            // No mesh or audio is needed to exercise storage; disable rendering during the test.
            ((Behaviour)glass).enabled = false;
            var shatter = GlassType.GetMethod("Shatter", Any);
            int budget = (int)GlassType.GetMethod("ShardBudget", Any).Invoke(glass, null);
            var pane = new OfficeMapData.Pane { center = Vector3.up * 2f, size = new Vector3(3f, 3f, 0.04f) };
            FieldInfo storage = GlassType.GetField("shards", Any);
            var original = (Array)storage.GetValue(glass);
            for (int i = 0; i < 100; i++) shatter.Invoke(glass, new object[] { pane });
            Assert.AreSame(original, storage.GetValue(glass));
            Assert.AreEqual(250, original.Length);
            Assert.AreEqual(budget, (int)GlassType.GetField("activeShards", Any).GetValue(glass));
            // Advancing beyond every lifetime must release the slots even without a camera.
            GlassType.GetMethod("UpdateShards", Any).Invoke(glass, new object[] { 10f });
            Assert.AreEqual(0, (int)GlassType.GetField("activeShards", Any).GetValue(glass));
            shatter.Invoke(glass, new object[] { pane });
            Assert.Greater((int)GlassType.GetField("activeShards", Any).GetValue(glass), 0);
            yield return null;
        }
        finally { Object.Destroy(root); }
    }

    private static Mesh FindMesh(GameObject root, string name)
    {
        foreach (MeshFilter filter in root.GetComponentsInChildren<MeshFilter>())
            if (filter.name == name) return filter.sharedMesh;
        Assert.Fail("Missing glass mesh: " + name);
        return null;
    }
}
