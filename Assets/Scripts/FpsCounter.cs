using UnityEngine;
using UnityEngine.UI;

// A small frame rate readout at the bottom of the screen, in the middle, turned on in Settings (GameSettings.ShowFps).
// Shows the frames per second and the average and slowest frame time over the last half second,
// so you can tell a steady low frame rate from one that stutters. In the browser it also shows the
// resolution the world is drawn at, while BrowserGraphics has lowered it. Lives for the whole session,
// over every scene and menu.
public class FpsCounter : MonoBehaviour
{
    private const float Interval = 0.5f;

    private static FpsCounter instance;
    private Canvas canvas;
    private Text text;
    private int frames;
    private float elapsed, slowest;
    private readonly float[] recentFrames = new float[300];
    private readonly float[] sortedFrames = new float[300];
    private int sampleCount, nextSample;
    private float benchmarkStart, benchmarkEnd;
    private bool benchmarking;
    private float[] benchmarkFrames;
    private int benchmarkCount, benchmarkTotal, benchmarkSpikes;
    private double benchmarkMs;
    private float benchmarkWorst, minScale, maxScale;
    private int benchmarkWidth, benchmarkHeight, benchmarkQuality, benchmarkRevision;
    private ulong benchmarkScene;
    private string benchmarkContext;
    private static string lastReport;

    public static string PerformanceReport => lastReport ?? Diagnostics();

    public static void StartBenchmark()
    {
        if (instance != null) instance.BeginBenchmark();
    }

    private static string Diagnostics()
    {
        return $"Capshots {Application.version} | {Application.platform} | {SystemInfo.operatingSystem}\n" +
            $"GPU: {SystemInfo.graphicsDeviceName} ({SystemInfo.graphicsDeviceType}) | CPU: {SystemInfo.processorCount} logical cores\n" +
            $"Canvas: {Screen.width}x{Screen.height} | quality: {GameSettings.QualityName} | render scale: {BrowserGraphics.RenderScale:P0}\n" +
            (Browser.IsBrowser ? $"Browser: {Browser.DiagnosticInfo}\nAdaptive: {GameSettings.BrowserAdaptive}, ceiling: {GameSettings.BrowserScale}%, goal: {GameSettings.BrowserTarget} FPS\nParticles: {GameSettings.BrowserParticleNames[GameSettings.BrowserParticles]} | postprocessing: {GameSettings.BrowserPostProcessing} | frame limit: {(GameSettings.BrowserFrameLimit < 0 ? "native" : GameSettings.BrowserFrameLimit + " FPS")}\n" : "");
    }

    private void BeginBenchmark()
    {
        // Allocate only on explicit request, never on the normal frame path.
        if (benchmarkFrames == null) benchmarkFrames = new float[16384];
        resultUntil = 0f;
        benchmarkStart = Time.realtimeSinceStartup + 5f;
        benchmarkEnd = benchmarkStart + 30f;
        benchmarkCount = benchmarkTotal = benchmarkSpikes = 0;
        benchmarkMs = benchmarkWorst = 0f;
        minScale = 1f;
        maxScale = 0f;
        benchmarkScene = UnityEngine.SceneManagement.SceneManager.GetActiveScene().handle.GetRawData();
        benchmarkWidth = Screen.width;
        benchmarkHeight = Screen.height;
        benchmarkQuality = QualitySettings.GetQualityLevel();
        benchmarkRevision = GameSettings.BrowserVideoRevision;
        benchmarkContext = Diagnostics() + "Scene: " + UnityEngine.SceneManagement.SceneManager.GetActiveScene().name;
        benchmarking = true;
        Refresh();
    }

    private void FinishBenchmark(string report)
    {
        benchmarking = false;
        lastReport = report;
        Debug.Log(report);
        // Keep the result available via settings even when the FPS overlay is normally disabled.
        resultUntil = Time.realtimeSinceStartup + 8f;
        canvas.enabled = true;
    }

    private float resultUntil;

    private void SampleBenchmark(float dt)
    {
        if (!benchmarking) return;
        float now = Time.realtimeSinceStartup;
        if (!Application.isFocused || UnityEngine.SceneManagement.SceneManager.GetActiveScene().handle.GetRawData() != benchmarkScene ||
            Screen.width != benchmarkWidth || Screen.height != benchmarkHeight || QualitySettings.GetQualityLevel() != benchmarkQuality ||
            GameSettings.BrowserVideoRevision != benchmarkRevision)
        {
            FinishBenchmark("Benchmark cancelled: focus, scene, resolution or graphics settings changed.\n" + benchmarkContext);
            return;
        }
        if (now < benchmarkStart) return;
        // Ignore the frame that straddles the countdown boundary; sample complete frames only.
        if (dt > 0f && float.IsFinite(dt) && now - dt >= benchmarkStart && now <= benchmarkEnd)
        {
            float ms = dt * 1000f;
            benchmarkTotal++;
            benchmarkMs += ms;
            benchmarkWorst = Mathf.Max(benchmarkWorst, ms);
            if (ms > 33.33f) benchmarkSpikes++;
            if (benchmarkCount < benchmarkFrames.Length) benchmarkFrames[benchmarkCount++] = ms;
            minScale = Mathf.Min(minScale, BrowserGraphics.RenderScale);
            maxScale = Mathf.Max(maxScale, BrowserGraphics.RenderScale);
        }
        if (now < benchmarkEnd) return;
        FrameTimeStats.Summarize(benchmarkFrames, benchmarkCount, out float low, out float p99);
        float average = benchmarkMs > 0 ? (float)(1000d * benchmarkTotal / benchmarkMs) : 0f;
        FinishBenchmark(benchmarkContext + $"\n30s benchmark: {benchmarkTotal} frames | avg {average:0.0} FPS | 1% low {low:0.0} FPS | p99 {p99:0.0} ms | max {benchmarkWorst:0.0} ms | >33ms {benchmarkSpikes} | world scale {minScale:P0}–{maxScale:P0}" +
            (benchmarkTotal > benchmarkCount ? " | percentile sample truncated" : ""));
    }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    private static void Create()
    {
        if (instance != null) return;
        var go = new GameObject("FPS Counter");
        DontDestroyOnLoad(go);
        instance = go.AddComponent<FpsCounter>();
#if UNITY_EDITOR || DEVELOPMENT_BUILD
        go.AddComponent<CombatFrameCapture>();
#endif
    }

    private void Awake()
    {
        canvas = gameObject.AddComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = 1001; // Above everything, the loading screen included
        CanvasScaler scaler = gameObject.AddComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1920f, 1080f);
        scaler.matchWidthOrHeight = 0.5f;

        var label = new GameObject("Text", typeof(RectTransform), typeof(Text), typeof(Shadow));
        label.transform.SetParent(transform, false);
        text = label.GetComponent<Text>();
        text.font = UITheme.Font != null ? UITheme.Font : Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
        text.fontSize = 16;
        text.color = Color.white;
        text.alignment = TextAnchor.LowerCenter;
        text.raycastTarget = false;
        text.horizontalOverflow = HorizontalWrapMode.Overflow;
        text.verticalOverflow = VerticalWrapMode.Overflow;
        label.GetComponent<Shadow>().effectColor = new Color(0f, 0f, 0f, 0.8f);
        RectTransform rect = text.rectTransform;
        // Bottom centre: the one edge nothing else uses, in a match (the kill feed is top right) or the menu
        rect.anchorMin = rect.anchorMax = rect.pivot = new Vector2(0.5f, 0f);
        rect.anchoredPosition = new Vector2(0f, 4f);
        rect.sizeDelta = new Vector2(400f, 20f);

        canvas.enabled = GameSettings.ShowFps;
        GameSettings.ShowFpsChanged += Refresh;
    }

    private void OnDestroy()
    {
        GameSettings.ShowFpsChanged -= Refresh;
    }

    private void Refresh()
    {
        canvas.enabled = GameSettings.ShowFps || benchmarking || Time.realtimeSinceStartup < resultUntil;
        frames = 0;
        elapsed = slowest = 0f;
        sampleCount = nextSample = 0;
    }

    private void Update()
    {
        if (!GameSettings.ShowFps && !benchmarking && Time.realtimeSinceStartup >= resultUntil)
        {
            if (canvas.enabled) canvas.enabled = false;
            return;
        }
        if (!canvas.enabled) canvas.enabled = true;

        // The font comes from the first menu that loads, after this was made
        if (UITheme.Font != null && text.font != UITheme.Font) text.font = UITheme.Font;

        float dt = Time.unscaledDeltaTime;
        SampleBenchmark(dt);
        if (dt > 0f && float.IsFinite(dt))
        {
            recentFrames[nextSample] = dt * 1000f;
            nextSample = (nextSample + 1) % recentFrames.Length;
            sampleCount = Mathf.Min(sampleCount + 1, recentFrames.Length);
        }
        frames++;
        elapsed += dt;
        if (dt > slowest) slowest = dt;
        if (elapsed < Interval) return;

        float fps = frames / elapsed;
        float average = elapsed / frames * 1000f;
        Color colour = fps >= 55f ? new Color(0.5f, 1f, 0.5f) : fps >= 30f ? new Color(1f, 0.85f, 0.3f) : new Color(1f, 0.4f, 0.4f);
        text.text = $"<color=#{ColorUtility.ToHtmlStringRGB(colour)}>{Mathf.RoundToInt(fps)} FPS</color>   {average:0.0} ms   <color=#FFFFFF99>MAX {slowest * 1000f:0} ms</color>";
        if (sampleCount >= 60)
        {
            System.Array.Copy(recentFrames, sortedFrames, sampleCount);
            FrameTimeStats.Summarize(sortedFrames, sampleCount, out float low, out _);
            text.text += $"   <color=#FFFFFF99>1% LOW {low:0}</color>";
        }
#if UNITY_EDITOR || DEVELOPMENT_BUILD
        if (!GamePrewarmer.Ready) text.text += "   <color=#FFFFFF99>WARMING</color>";
#endif
        // The browser lowers the resolution when frames are slow (BrowserGraphics)
        if (Browser.IsBrowser) text.text += $"   <color=#FFFFFF99>RES {Mathf.RoundToInt(BrowserGraphics.RenderScale * 100f)}%</color>";
        if (benchmarking)
        {
            float now = Time.realtimeSinceStartup;
            text.text += now < benchmarkStart ? $"   BENCHMARK IN {Mathf.CeilToInt(benchmarkStart - now)}s" : $"   BENCHMARK {Mathf.CeilToInt(benchmarkEnd - now)}s";
        }
        else if (Time.realtimeSinceStartup < resultUntil)
            text.text += lastReport != null && lastReport.StartsWith("Benchmark cancelled") ? "   BENCHMARK CANCELLED" : "   BENCHMARK COMPLETE — COPY REPORT IN SETTINGS";
        frames = 0;
        elapsed = slowest = 0f;
    }
}
