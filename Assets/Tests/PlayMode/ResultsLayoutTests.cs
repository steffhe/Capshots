using System;
using System.Collections;
using System.Reflection;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

public class ResultsLayoutTests
{
    [UnityTest]
    public IEnumerator ResultsStayInsideMatchCanvasWhenViewportChanges()
    {
        Type managerType = Type.GetType("Manager, Assembly-CSharp", true);
        const BindingFlags privateInstance = BindingFlags.NonPublic | BindingFlags.Instance;
        var scaler = managerType.GetMethod("ResizeResults", privateInstance);
        var resultsField = managerType.GetField("resultsRoot", privateInstance);
        var host = new GameObject("Inactive Match Manager");
        host.SetActive(false);
        var manager = host.AddComponent(managerType);

        var viewport = new GameObject("Viewport", typeof(RectTransform)).GetComponent<RectTransform>();
        var results = new GameObject("Results", typeof(RectTransform)).GetComponent<RectTransform>();
        results.SetParent(viewport, false);
        results.sizeDelta = new Vector2(1440f, 864f);
        resultsField.SetValue(manager, results);

        try
        {
            Vector2[] resolutions =
            {
                new Vector2(1280f, 720f),
                new Vector2(1920f, 1080f),
                new Vector2(2560f, 1440f),
                new Vector2(3440f, 1440f),
                new Vector2(960f, 540f),
                new Vector2(800f, 600f),
            };
            foreach (Vector2 resolution in resolutions)
            {
                // The map canvases scale with width against a 1920 × 1080 reference.
                viewport.sizeDelta = resolution / (resolution.x / 1920f);
                scaler.Invoke(manager, null);
                yield return null;
                Assert.LessOrEqual(results.rect.width * results.localScale.x, viewport.rect.width - 31.9f);
                Assert.LessOrEqual(results.rect.height * results.localScale.y, viewport.rect.height - 31.9f);
                Assert.AreEqual(results.localScale.x, results.localScale.y);
            }
        }
        finally
        {
            UnityEngine.Object.Destroy(host);
            UnityEngine.Object.Destroy(viewport.gameObject);
        }
    }
}
