using System;
using System.Collections;
using System.IO;
using UnityEngine;
using UnityEngine.Rendering;
#if UNITY_EDITOR || DEVELOPMENT_BUILD
using UnityEngine.InputSystem;
#endif

// Optional target/API/quality-specific PSO warmup. Collections must be captured on real players;
// an absent or mismatched collection is not an error and never blocks joining.
public sealed class GraphicsWarmup : MonoBehaviour
{
    private static string Key => Application.platform + "_" + SystemInfo.graphicsDeviceType + "_" + QualitySettings.names[QualitySettings.GetQualityLevel()];

    public static IEnumerator WarmCaptured()
    {
#if !UNITY_WEBGL
        if (SystemInfo.graphicsDeviceType != GraphicsDeviceType.Direct3D12 &&
            SystemInfo.graphicsDeviceType != GraphicsDeviceType.Vulkan) yield break;
        if (!SystemInfo.supportsParallelPSOCreation) yield break;
        TextAsset data = Resources.Load<TextAsset>("GraphicsStates/" + Key);
        if (data == null) yield break;
        GraphicsStateCollection states = new GraphicsStateCollection();
        try
        {
            if (!states.LoadFromJson(data.text) ||
                states.graphicsDeviceType != SystemInfo.graphicsDeviceType ||
                states.runtimePlatform != Application.platform ||
                states.qualityLevelName != QualitySettings.names[QualitySettings.GetQualityLevel()]) yield break;
            int remaining = states.totalGraphicsStateCount;
            while (!states.isWarmedUp && remaining > 0)
            {
                int batch = Mathf.Min(32, remaining);
                var handle = states.WarmUpProgressively(batch);
                // Complete each batch before starting the next. Don't leave a job referencing a
                // collection that is being destroyed if startup is cancelled.
                handle.Complete();
                remaining -= batch;
                yield return null;
            }
        }
        finally { Destroy(states); }
#endif
    }

#if UNITY_EDITOR || DEVELOPMENT_BUILD
    private GraphicsStateCollection trace;
    private string captureKey;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
    private static void Install()
    {
        GameObject root = new GameObject("Graphics state capture (F9)");
        DontDestroyOnLoad(root);
        root.AddComponent<GraphicsWarmup>();
    }

    private void Update()
    {
        if (Keyboard.current != null && Keyboard.current.f9Key.wasPressedThisFrame)
        {
            if (trace == null) BeginCapture();
            else EndCapture();
        }
    }

    public void BeginCapture()
    {
        if (trace != null) return;
        captureKey = Key;
        trace = new GraphicsStateCollection();
        trace.BeginTrace();
        Debug.Log("Capshots graphics state trace started: " + captureKey);
    }

    public void EndCapture()
    {
        if (trace == null) return;
        try
        {
            trace.EndTrace();
            string path = Path.Combine(Application.persistentDataPath, captureKey + ".graphicsstate");
            trace.SaveToFile(path);
            Debug.Log("Capshots graphics state trace saved to " + path + " (" + trace.totalGraphicsStateCount + " states)");
        }
        finally { Destroy(trace); trace = null; }
    }

    private void OnDestroy() => EndCapture();
#endif
}
