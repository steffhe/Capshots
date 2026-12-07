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
        Unity.Jobs.JobHandle pending = default;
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
                pending = states.WarmUpProgressively(batch);
                while (!pending.IsCompleted) yield return null;
                pending.Complete();
                remaining -= batch;
                yield return null;
            }
        }
        finally { pending.Complete(); Destroy(states); }
#endif
        yield break; // WebGL compiles out the PSO code but still needs an iterator.
    }

#if UNITY_EDITOR || DEVELOPMENT_BUILD
    private GraphicsStateCollection trace;
    private string captureKey;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
    private static void Install()
    {
        GameObject root = new GameObject("Graphics state capture (F9)");
        DontDestroyOnLoad(root);
        GraphicsWarmup capture = root.AddComponent<GraphicsWarmup>();
        if (Array.IndexOf(Environment.GetCommandLineArgs(), "-capshots-trace-graphics") >= 0)
            capture.BeginCapture();
    }

    private void Update()
    {
        bool toggle = Keyboard.current != null && Keyboard.current.f9Key.wasPressedThisFrame;
        // Android development builds can capture without attaching a physical keyboard.
        // A three-finger chord in the menu only; never intercept touch input during combat.
        if (!toggle && Application.isMobilePlatform && Manager.Instance == null && Touchscreen.current != null)
        {
            int held = 0;
            bool pressed = false;
            foreach (var touch in Touchscreen.current.touches)
            {
                if (touch.press.isPressed) held++;
                if (touch.press.wasPressedThisFrame) pressed = true;
            }
            toggle = held >= 3 && pressed;
        }
        if (toggle)
        {
            if (trace == null) BeginCapture();
            else EndCapture();
        }
    }

    public void BeginCapture()
    {
        if (trace != null) return;
        if (SystemInfo.graphicsDeviceType != GraphicsDeviceType.Direct3D12 &&
            SystemInfo.graphicsDeviceType != GraphicsDeviceType.Vulkan)
        {
            Debug.Log("Capshots PSO capture requires Vulkan or Direct3D12.");
            return;
        }
        captureKey = Key;
        try
        {
            trace = new GraphicsStateCollection();
            trace.BeginTrace();
            Debug.Log("Capshots graphics state trace started: " + captureKey);
        }
        catch (Exception e)
        {
            if (trace != null) Destroy(trace);
            trace = null;
            Debug.LogWarning("Capshots PSO trace unavailable: " + e.Message);
        }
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
        catch (Exception e) { Debug.LogWarning("Capshots PSO trace could not be saved: " + e.Message); }
        finally { Destroy(trace); trace = null; }
    }

    private void OnApplicationQuit() => EndCapture();
    private void OnDestroy() => EndCapture();
#endif
}
