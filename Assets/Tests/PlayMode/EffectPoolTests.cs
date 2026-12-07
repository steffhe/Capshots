using System;
using System.Collections;
using System.Reflection;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;
using Object = UnityEngine.Object;

public class EffectPoolTests
{
    private const BindingFlags Any = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance;
    private static Type Effect(string name) => Type.GetType(name + ", Assembly-CSharp", true);

    [UnityTest]
    public IEnumerator WarpAndKillSparkFactoriesAreInactiveAndSilent()
    {
        var warp = (Component)Effect("WarpFlash").GetMethod("Create", Any).Invoke(null, null);
        var spark = (Component)Effect("KillSpark").GetMethod("Create", Any).Invoke(null, new object[] { false, true });
        try
        {
            Assert.IsFalse(warp.gameObject.activeSelf);
            Assert.IsFalse(warp.GetComponent<Light>().enabled);
            Assert.IsFalse(spark.gameObject.activeSelf);
            Assert.IsFalse(spark.GetComponent<Light>().enabled);
            Assert.IsFalse(spark.GetComponent<AudioSource>().isPlaying);
            Assert.AreEqual(14, spark.GetComponentsInChildren<MeshRenderer>(true).Length);
            yield return null;
        }
        finally
        {
            Object.Destroy(warp.gameObject);
            Object.Destroy(spark.gameObject);
        }
    }

    [UnityTest]
    public IEnumerator PlasmaBlastReusesGeometryAndResetsItsAge()
    {
        Type type = Effect("PlasmaBlast");
        var blast = (Component)type.GetMethod("Create", Any).Invoke(null, null);
        var build = type.GetMethod("Build", Any);
        var step = type.GetMethod("StepVisual", Any);
        // Don't return the test object to a live pool; validate the exact same visual reset path.
        type.GetField("reusable", Any).SetValue(blast, false);
        try
        {
            Assert.IsFalse(blast.gameObject.activeSelf);
            var before = blast.GetComponentsInChildren<MeshRenderer>(true);
            Assert.AreEqual(91, before.Length);
            build.Invoke(blast, new object[] { Color.red, true });
            // End the bubble but keep the embers. Rebuilding should restore the bubble and sparks.
            step.Invoke(blast, new object[] { 0.6f });
            build.Invoke(blast, new object[] { Color.blue, true });
            var after = blast.GetComponentsInChildren<MeshRenderer>(true);
            CollectionAssert.AreEqual(before, after);
            Assert.AreEqual(0f, (float)type.GetField("age", Any).GetValue(blast));
            Assert.IsTrue(blast.GetComponent<Light>().enabled);
            foreach (var renderer in after) Assert.IsTrue(renderer.gameObject.activeSelf);
            yield return null;
        }
        finally { Object.Destroy(blast.gameObject); }
    }
}
