using UnityEngine;
using UnityEngine.UI;

// A small frame rate readout at the bottom of the screen, in the middle, turned on in Settings (GameSettings.ShowFps).
// Shows the frames per second and the average and slowest frame time over the last half second,
// so you can tell a steady low frame rate from one that stutters. In the browser it also shows the
// resolution the world is drawn at, while BrowserGraphics has lowered it. Lives for the whole session,
// over every scene and menu.
public partial class FpsCounter : MonoBehaviour
{
    private const float Interval = 0.5f;
    private readonly System.Text.StringBuilder readout = new System.Text.StringBuilder(256);

    private static FpsCounter instance;
    private Canvas canvas;
    private Text text;
    private int frames;
    private float elapsed, slowest;
    private readonly float[] recentFrames = new float[300];
    private readonly float[] sortedFrames = new float[300];
    private int sampleCount, nextSample;
    private double benchmarkStart, benchmarkDeadline, benchmarkPrevious;
    private bool benchmarking, sampling, warmupAtRequest;
    private float[] benchmarkFrames;
    private int benchmarkCount, benchmarkTotal, benchmarkSpikes, benchmarkWarmFrames;
    private int benchmarkSeconds = 30, lastSeconds = 30, gcStart, heapStart, downStart, upStart, rollbackStart, hitchStart, gcWindowStart;
    private long managedStart, allocatedStart;
    private int lateGoalFrames, consecutiveLate, longestLate, initialGoal;
    private int initialLimit, initialSync;
    private float targetBudgetMs;
    // What happened around each frame over 33 ms (that frame or the one before, whose rendering the
    // interval includes), so a phone report says which events the slow frames come with
    internal const int GunfireEvent = 1, KillEvent = 2, CapshotEvent = 4, WarpEvent = 8;
    private static int eventFrame, eventMask, previousEventMask;
    private int spikeGunfire, spikeKill, spikeCapshot, spikeWarp, spikeGc, spikeOther, lastGcCount;
    // The same events over all frames, to tell a cause from something that happens nearly every frame
    private int allGunfire, allKill, allCapshot, allWarp;
    // Time spent setting up each drone that spawned (Player.Spawned: the body, gun, hat and effects)
    private int bodyBuilds;
    private double bodyBuildMs, bodyBuildWorst;
    // Creating each drone's Player object before that (NetworkObjectTimer: prefab instantiate and Awake),
    // and the frames around a warp-in, so what's left of them is drawing and the rest of the frame
    private int droneCreates, warpFrames;
    private double droneCreateMs, droneCreateWorst, warpFrameMs, warpFrameWorst;
    // Of those frames: the game thread's whole frame (player loop) and the camera drawing in it, mean and at the worst frame
    private double warpLoopMs, warpDrawMs, warpWorstLoop, warpWorstDraw;

    internal static bool Sampling => instance != null && instance.sampling;

    internal static void RecordDroneCreate(double ms)
    {
        if (instance == null || !instance.sampling) return;
        instance.droneCreates++;
        instance.droneCreateMs += ms;
        instance.droneCreateWorst = System.Math.Max(instance.droneCreateWorst, ms);
    }

    private string ScaleTimes()
    {
        var times = new System.Text.StringBuilder();
        for (int i = 0; i < scaleSeconds.Length; i++)
        {
            if (scaleSeconds[i] < .05f) continue;
            if (times.Length > 0) times.Append(" | ");
            times.Append($"{BrowserGraphics.MinScale + i * .05f:P0} {scaleSeconds[i]:0.0}s");
        }
        return times.Length > 0 ? times.ToString() : "n/a";
    }

    internal static void RecordBodyBuild(double ms)
    {
        if (instance == null || !instance.sampling) return;
        instance.bodyBuilds++;
        instance.bodyBuildMs += ms;
        instance.bodyBuildWorst = System.Math.Max(instance.bodyBuildWorst, ms);
    }

    internal static void MarkEvent(int frameEvent)
    {
        if (instance == null || !instance.sampling) return;
        CurrentEvents();
        eventMask |= frameEvent;
    }

    private static int CurrentEvents()
    {
        int frame = Time.frameCount;
        if (eventFrame != frame)
        {
            previousEventMask = eventFrame == frame - 1 ? eventMask : 0;
            eventMask = 0;
            eventFrame = frame;
        }
        return eventMask | previousEventMask;
    }
    private static readonly System.Collections.Generic.List<(string Key, float Avg, float Low)> history = new System.Collections.Generic.List<(string, float, float)>(12);
    private string benchmarkKey;
    public static int LastBenchmarkSeconds => instance != null ? instance.lastSeconds : 30;
    private double benchmarkMs;
    private float benchmarkWorst, minScale, maxScale;
    private int benchmarkWidth, benchmarkHeight, benchmarkQuality, benchmarkRevision, benchmarkPlayers;
    private ulong benchmarkScene;
    private Manager benchmarkManager;
    private string benchmarkContext, benchmarkSceneName;
    private static string lastReport, lastSummary, lastCancellation;
    private static readonly float[] lastGraph = new float[30];
    private readonly float[] workingGraph = new float[30];
    // Seconds of the sample spent at each world scale, 60% to 100% in the controller's 5% steps
    private readonly float[] scaleSeconds = new float[9];
    private float resultUntil;
    public static string PerformanceReport => (lastReport ?? Diagnostics()) + (instance != null ? instance.MatchHistory() : "");
    public static string BenchmarkSummary => lastCancellation != null
        ? lastCancellation + (lastSummary != null ? "\nGraph/report: previous completed sample." : "")
        : lastSummary ?? "No completed sample. Start a benchmark in gameplay or the menu.";
    public static bool BenchmarkRunning => instance != null && instance.benchmarking;
    public static float GraphValue(int index) => index >= 0 && index < lastGraph.Length ? lastGraph[index] : 0f;

    public static void StartBenchmark(int seconds = 30)
    {
        if (instance != null && !instance.benchmarking) instance.BeginBenchmark(seconds);
    }

    public static void CancelBenchmark()
    {
        if (BenchmarkRunning) instance.FinishBenchmark("Benchmark cancelled by player.", false);
    }

    private static string Diagnostics()
    {
        return $"Capshots {Application.version} | {Application.platform} | {SystemInfo.operatingSystem}\n" +
            $"GPU: {SystemInfo.graphicsDeviceName} ({SystemInfo.graphicsDeviceType}) | Unity-reported logical processors: {SystemInfo.processorCount}\n" +
            $"Canvas: {Screen.width}x{Screen.height} | quality: {GameSettings.QualityName} | render scale: {BrowserGraphics.RenderScale:P0} | cel shading: {GameSettings.ToonStrength:P0}\n" +
            (Browser.IsBrowser ? $"Browser: {Browser.DiagnosticInfo}\n" : "") +
            (GameSettings.HasAdaptiveVideo ? $"Adaptive: {GameSettings.BrowserAdaptive}, ceiling: {GameSettings.BrowserScale}%, requested goal: {GameSettings.BrowserTarget}, effective goal: {BrowserGraphics.EffectiveGoal} FPS\nParticles: {GameSettings.BrowserParticleNames[GameSettings.BrowserParticles]} | shadows: {GameSettings.ShadowName(GameSettings.BrowserShadows)} | postprocessing: {GameSettings.BrowserPostNames[GameSettings.BrowserPostMode]} | anti-aliasing: {GameSettings.BrowserFxaa} | frame limit: {GameSettings.FrameLimit} | auto effect step: {BrowserGraphics.EffectStep} (post {BrowserGraphics.EffectivePost}, shadows {BrowserGraphics.EffectiveShadows}, particles {BrowserGraphics.EffectiveParticles}) | MSAA requested: {GameSettings.MsaaName(GameSettings.BrowserMsaa)} | pipeline MSAA: {GameSettings.MsaaName(BrowserGraphics.AppliedMsaa)} | sample probe 2x/4x: {(BrowserGraphics.MsaaChecked ? $"{BrowserGraphics.SupportsMsaa2}/{BrowserGraphics.SupportsMsaa4}" : "not checked")}\n" : "");
    }

    private void BeginBenchmark(int seconds)
    {
        benchmarkSeconds = seconds == 120 ? 120 : seconds == 60 ? 60 : 30;
        int capacity = benchmarkSeconds * 500;
        if (benchmarkFrames == null || benchmarkFrames.Length < capacity) benchmarkFrames = new float[capacity];
        resultUntil = 0f;
        lastCancellation = null;
        double now = Time.realtimeSinceStartupAsDouble;
        benchmarkStart = now + 5d;
        benchmarkDeadline = now + 30d;
        benchmarkPrevious = 0d;
        benchmarkCount = benchmarkTotal = benchmarkSpikes = benchmarkWarmFrames = lateGoalFrames = 0;
        benchmarkMs = benchmarkWorst = 0f;
        minScale = 1f;
        maxScale = 0f;
        System.Array.Clear(workingGraph, 0, workingGraph.Length);
        benchmarkScene = UnityEngine.SceneManagement.SceneManager.GetActiveScene().handle.GetRawData();
        benchmarkSceneName = UnityEngine.SceneManagement.SceneManager.GetActiveScene().name;
        benchmarkWidth = Screen.width;
        benchmarkHeight = Screen.height;
        benchmarkQuality = QualitySettings.GetQualityLevel();
        benchmarkRevision = GameSettings.BrowserVideoRevision;
        initialLimit = Application.targetFrameRate;
        initialSync = QualitySettings.vSyncCount;
        consecutiveLate = longestLate = 0;
        benchmarkManager = Manager.Instance;
        benchmarkPlayers = benchmarkManager != null ? benchmarkManager.playerInfo.Count : 0;
        warmupAtRequest = GamePrewarmer.MapWarmupPending || !GamePrewarmer.Ready;
        benchmarkContext = Diagnostics() + "Scene: " + benchmarkSceneName;
        benchmarking = true;
        sampling = false;
        Refresh();
    }

    private void FinishBenchmark(string report, bool completed)
    {
        StopCounters();
        benchmarking = sampling = false;
        if (completed) { lastReport = report; lastCancellation = null; }
        else lastCancellation = report;
        Debug.Log(report);
        resultUntil = Time.realtimeSinceStartup + 8f;
        canvas.enabled = true;
    }

    private void OnApplicationPause(bool paused)
    {
        // The app may not render a single background frame before it resumes.
        lastObservedFrame = -1;
        if (paused && benchmarking) FinishBenchmark("Benchmark cancelled: app suspended.", false);
    }

    private void OnApplicationFocus(bool focused)
    {
        lastObservedFrame = -1;
        if (!focused && benchmarking) FinishBenchmark("Benchmark cancelled: focus lost.", false);
    }

    private void SampleBenchmark()
    {
        if (!benchmarking) return;
        double now = Time.realtimeSinceStartupAsDouble;
        if (!Application.isFocused || !Browser.IsVisible || UnityEngine.SceneManagement.SceneManager.GetActiveScene().handle.GetRawData() != benchmarkScene ||
            Screen.width != benchmarkWidth || Screen.height != benchmarkHeight || QualitySettings.GetQualityLevel() != benchmarkQuality ||
            GameSettings.BrowserVideoRevision != benchmarkRevision || Manager.Instance != benchmarkManager ||
            (!Browser.IsBrowser && (Application.targetFrameRate != initialLimit || QualitySettings.vSyncCount != initialSync)))
        {
            FinishBenchmark("Benchmark cancelled: focus, scene, resolution or graphics settings changed.", false);
            return;
        }
        bool paused = benchmarkManager != null && Pause.paused;
        bool waiting = paused || GamePrewarmer.MapWarmupPending || !GamePrewarmer.Ready ||
            (benchmarkManager != null && !benchmarkManager.InRange && !benchmarkManager.CountsForSummary);
        if (!sampling)
        {
            if (now >= benchmarkDeadline) { FinishBenchmark("Benchmark cancelled: gameplay or warmup was not ready.", false); return; }
            if (waiting) { benchmarkStart = now + 5d; return; }
            if (now < benchmarkStart) return;
            sampling = true;
            benchmarkStart = benchmarkPrevious = now;
            BeginCounters();
            workloadChanged = false;
            role = Role(benchmarkManager);
            benchmarkPlayers = Participants(benchmarkManager, out botCount);
            gcStart = System.GC.CollectionCount(0);
            lastGcCount = gcStart;
            spikeGunfire = spikeKill = spikeCapshot = spikeWarp = spikeGc = spikeOther = 0;
            allGunfire = allKill = allCapshot = allWarp = 0;
            bodyBuilds = 0;
            System.Array.Clear(scaleSeconds, 0, scaleSeconds.Length);
            bodyBuildMs = bodyBuildWorst = 0d;
            droneCreates = 0;
            droneCreateMs = droneCreateWorst = warpFrameMs = warpFrameWorst = 0d;
            warpLoopMs = warpDrawMs = warpWorstLoop = warpWorstDraw = 0d;
            managedStart = System.GC.GetTotalMemory(false);
            allocatedStart = UnityEngine.Profiling.Profiler.GetTotalAllocatedMemoryLong();
            heapStart = Browser.WasmHeapMiB;
            downStart = BrowserGraphics.LowerCount;
            upStart = BrowserGraphics.RaiseCount;
            rollbackStart = BrowserGraphics.RollbackCount;
            hitchStart = BrowserGraphics.HitchCount;
            gcWindowStart = BrowserGraphics.GcWindowCount;
            initialGoal = GameSettings.HasAdaptiveVideo && !GameSettings.IsDesktop ? BrowserGraphics.EffectiveGoal : initialLimit;
            if (!Browser.IsBrowser && initialSync > 0 && !GameSettings.HasFrameRate)
                initialGoal = Mathf.RoundToInt((float)Screen.currentResolution.refreshRateRatio.value / initialSync);
            targetBudgetMs = initialGoal > 0 ? 1000f / initialGoal : 0f;
            benchmarkKey = $"touch={TouchControls.UsingTouch}|{role}|{botCount}|{benchmarkSceneName}|{(benchmarkManager != null ? benchmarkManager.mode.ToString() : "menu")}|{benchmarkPlayers}|{benchmarkWidth}x{benchmarkHeight}|{benchmarkQuality}|{benchmarkSeconds}";
            if (partTest) benchmarkKey += "|cel shading parts";
            if (GameSettings.HasAdaptiveVideo) benchmarkKey += $"|{GameSettings.BrowserScale}|{GameSettings.BrowserAdaptive}|{GameSettings.BrowserParticles}|{GameSettings.BrowserShadows}|{GameSettings.BrowserPostMode}|{GameSettings.BrowserFxaa}|{initialLimit}|{BrowserGraphics.EffectiveGoal}|{BrowserGraphics.EffectStep}|{GameSettings.BrowserMsaa}|{BrowserGraphics.AppliedMsaa}";
            if (!GameSettings.HasAdaptiveVideo || GameSettings.IsDesktop) benchmarkKey += $"|toon {GameSettings.ToonStrength:0.00}|limit {initialLimit}|sync {initialSync}|goal {initialGoal}";
            benchmarkContext = Diagnostics() + "Scene: " + benchmarkSceneName +
                (benchmarkManager != null ? $" | mode: {benchmarkManager.mode} | participants: {benchmarkPlayers}" : $" | participants: {benchmarkPlayers}") + $" | {role} | bots: {botCount}";
            return;
        }
        if (paused || (benchmarkManager != null && !benchmarkManager.InRange && !benchmarkManager.CountsForSummary))
        {
            FinishBenchmark("Benchmark cancelled: gameplay paused or match ended.", false);
            return;
        }
        draws.Read();
        SampleDrawSources(Time.unscaledTime);
        passes.Read();
        materials.Read();
        mainThread.Read();
        gcBytes.Read();
        ReadMemory();
        int players = Participants(benchmarkManager, out int bots);
        workloadChanged |= players != benchmarkPlayers || bots != botCount || role != Role(benchmarkManager);
        // Include the complete last interval even when a hitch crosses the 30-second boundary.
        float ms = (float)((now - benchmarkPrevious) * 1000d);
        benchmarkPrevious = now;
        if (ms > 0f && float.IsFinite(ms))
        {
            SampleControls(ms);
            ReadSystems(ms, now - benchmarkStart);
            double frameDraw = frameCameraMs;
            frameCameraMs = 0d;
            benchmarkTotal++;
            benchmarkMs += ms;
            benchmarkWorst = Mathf.Max(benchmarkWorst, ms);
            int gcCount = System.GC.CollectionCount(0);
            bool collected = gcCount != lastGcCount;
            lastGcCount = gcCount;
            int events = CurrentEvents();
            if ((events & GunfireEvent) != 0) allGunfire++;
            if ((events & KillEvent) != 0) allKill++;
            if ((events & CapshotEvent) != 0) allCapshot++;
            if ((events & WarpEvent) != 0)
            {
                allWarp++;
                warpFrameMs += ms;
                double loop = systems[PlayerLoop].Last / 1e6;
                warpLoopMs += loop;
                warpDrawMs += frameDraw;
                if (ms > warpFrameWorst)
                {
                    warpWorstLoop = loop;
                    warpWorstDraw = frameDraw;
                }
                warpFrameWorst = System.Math.Max(warpFrameWorst, ms);
            }
            if (ms > 33.33f)
            {
                benchmarkSpikes++;
                if ((events & GunfireEvent) != 0) spikeGunfire++;
                if ((events & KillEvent) != 0) spikeKill++;
                if ((events & CapshotEvent) != 0) spikeCapshot++;
                if ((events & WarpEvent) != 0) spikeWarp++;
                if (collected) spikeGc++;
                if (events == 0 && !collected) spikeOther++;
            }
            if (targetBudgetMs > 0f && ms > targetBudgetMs * 1.20f)
            {
                lateGoalFrames++;
                longestLate = Mathf.Max(longestLate, ++consecutiveLate);
            }
            else consecutiveLate = 0;
            if (benchmarkCount < benchmarkFrames.Length) benchmarkFrames[benchmarkCount++] = ms;
            int bin = Mathf.Clamp((int)((now - benchmarkStart) * workingGraph.Length / benchmarkSeconds), 0, workingGraph.Length - 1);
            workingGraph[bin] = Mathf.Max(workingGraph[bin], ms);
            int scaleBin = Mathf.Clamp(Mathf.RoundToInt((BrowserGraphics.RenderScale - BrowserGraphics.MinScale) / .05f), 0, scaleSeconds.Length - 1);
            scaleSeconds[scaleBin] += ms / 1000f;
            minScale = Mathf.Min(minScale, BrowserGraphics.RenderScale);
            maxScale = Mathf.Max(maxScale, BrowserGraphics.RenderScale);
            if (GamePrewarmer.MapWarmupPending) benchmarkWarmFrames++;
        }
        if (now - benchmarkStart < benchmarkSeconds) return;
        if (benchmarkCount == 0) { FinishBenchmark("Benchmark cancelled: no valid frame samples.", false); return; }
        FrameTimeStats.Summarize(benchmarkFrames, benchmarkCount, out float low, out float p99, out float lowPointOne);
        float average = (float)(1000d * benchmarkTotal / benchmarkMs);
        workloadChanged |= touchSwitches > 0;
        lastSummary = $"{average:0.0} AVG FPS   |   {low:0.0} 1% LOW   |   {lowPointOne:0.0} 0.1% LOW\nP99 {p99:0.0} ms   |   MAX {benchmarkWorst:0.0} ms   |   >33 ms: {benchmarkSpikes}\nWORLD {minScale:P0}–{maxScale:P0}";
        int comparable = 0;
        float avgSum = 0f, lowSum = 0f;
        foreach (var run in history)
        {
            if (workloadChanged || run.Key != benchmarkKey) continue;
            comparable++;
            avgSum += run.Avg;
            lowSum += run.Low;
        }
        string repeated = comparable > 0 ? $"\nPrior comparable settings ({comparable} samples): {avgSum/comparable:0.0} avg / {lowSum/comparable:0.0} 1% low (activity may differ)." : "";
        if (!workloadChanged)
        {
            if (history.Count >= 12) history.RemoveAt(0);
            history.Add((benchmarkKey, average, low));
        }
        lastSeconds = benchmarkSeconds;
        System.Array.Copy(workingGraph, lastGraph, workingGraph.Length);
        FinishBenchmark(benchmarkContext + $"\nBenchmark {now - benchmarkStart:0.00}s | {benchmarkTotal} frames\n" + lastSummary +
            $"\nWarmup pending at request: {warmupAtRequest} | warmup frames during sample: {benchmarkWarmFrames} | end participants: {players}" +
            $"\nGC gen0 count delta: {System.GC.CollectionCount(0)-gcStart} (runtime dependent)" +
            $"\nManaged heap delta: {(System.GC.GetTotalMemory(false)-managedStart)/1048576d:+0.00;-0.00;0.00} MiB | Unity allocated delta: {(UnityEngine.Profiling.Profiler.GetTotalAllocatedMemoryLong()-allocatedStart)/1048576d:+0.00;-0.00;0.00} MiB" +
            (benchmarkSpikes > 0 ? $"\nFrames over 33 ms with (that or the previous frame; all frames in brackets): gunfire {spikeGunfire} ({allGunfire}) | drone destroyed {spikeKill} ({allKill}) | capshot {spikeCapshot} ({allCapshot}) | warp-in {spikeWarp} ({allWarp}) | GC {spikeGc} | none of these {spikeOther}" : "") +
            (GameSettings.HasAdaptiveVideo ? "\nTime at world scale: " + ScaleTimes() : "") +
            (bodyBuilds > 0 ? $"\nDrone spawns: {bodyBuilds}, set-up {bodyBuildMs / bodyBuilds:0.0} ms mean, {bodyBuildWorst:0.0} ms max" +
                (droneCreates > 0 ? $" | object creation ({droneCreates}) {droneCreateMs / droneCreates:0.0} ms mean, {droneCreateWorst:0.0} ms max" : "") : "") +
            (allWarp > 0 ? $"\nWarp-in frames (that or the previous frame): {allWarp}, {warpFrameMs / allWarp:0.0} ms mean, {warpFrameWorst:0.0} ms max" +
                $" | game thread {warpLoopMs / allWarp:0.0} ms mean, camera drawing {warpDrawMs / allWarp:0.0} ms mean | worst frame: game thread {warpWorstLoop:0.0} ms, camera drawing {warpWorstDraw:0.0} ms" : "") +
            (initialGoal > 0 ? $"\nLate relative to initial {initialGoal} FPS target (+20%): {lateGoalFrames}/{benchmarkTotal} | longest run: {longestLate} frames" : "") +
            (Browser.IsBrowser ? $"\nWASM heap: {heapStart} -> {Browser.WasmHeapMiB} MiB" : "") +
            (GameSettings.HasAdaptiveVideo ? $"\nAdaptive drops: {BrowserGraphics.LowerCount-downStart} | raises: {BrowserGraphics.RaiseCount-upStart} | rollbacks: {BrowserGraphics.RollbackCount-rollbackStart} | isolated hitches: {BrowserGraphics.HitchCount-hitchStart} | GC windows: {BrowserGraphics.GcWindowCount-gcWindowStart} | last decision: {BrowserGraphics.LastDecision} (session)" +
                "\nGPU time and input-to-display latency not measured; frame intervals are a pressure proxy." : "") +
            CounterReport() + repeated + (benchmarkTotal > benchmarkCount ? " | percentile sample truncated" : ""), true);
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
        rect.sizeDelta = new Vector2(600f, 44f);

        canvas.enabled = GameSettings.ShowFps;
        GameSettings.ShowFpsChanged += Refresh;
    }

    private void OnDestroy()
    {
        StopCounters();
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
        TrackMatch();
#if UNITY_EDITOR || DEVELOPMENT_BUILD
        if (!benchmarking && UnityEngine.InputSystem.Keyboard.current != null && UnityEngine.InputSystem.Keyboard.current.f7Key.wasPressedThisFrame)
        {
            if (GameSettings.ToonStrength < 1f) FinishBenchmark("Set cel shading to 100% before its cost test.", false);
            else
            {
                BeginBenchmark(60);
                partTest = true;
            }
        }
#endif
        if (!GameSettings.ShowFps && !benchmarking && Time.realtimeSinceStartup >= resultUntil)
        {
            if (canvas.enabled) canvas.enabled = false;
            return;
        }
        if (!canvas.enabled) canvas.enabled = true;

        // The font comes from the first menu that loads, after this was made
        if (UITheme.Font != null && text.font != UITheme.Font) text.font = UITheme.Font;

        float dt = Time.unscaledDeltaTime;
        SampleBenchmark();
        if (dt > 0f && float.IsFinite(dt))
        {
            recentFrames[nextSample] = dt * 1000f;
            nextSample = (nextSample + 1) % recentFrames.Length;
            sampleCount = Mathf.Min(sampleCount + 1, recentFrames.Length);
        }
        if (dt <= 0f || !float.IsFinite(dt)) return;
        frames++;
        elapsed += dt;
        if (dt > slowest) slowest = dt;
        if (elapsed < Interval) return;

        float fps = frames / elapsed;
        float average = elapsed / frames * 1000f;
        Color colour = fps >= 55f ? new Color(0.5f, 1f, 0.5f) : fps >= 30f ? new Color(1f, 0.85f, 0.3f) : new Color(1f, 0.4f, 0.4f);
        readout.Clear();
        readout.Append("<color=#").Append(ColorUtility.ToHtmlStringRGB(colour)).Append(">")
            .Append(Mathf.RoundToInt(fps)).Append(" FPS</color>   ").Append(average.ToString("0.0"))
            .Append(" ms   <color=#FFFFFF99>MAX ").Append((slowest * 1000f).ToString("0")).Append(" ms</color>");
        if (sampleCount >= 60)
        {
            System.Array.Copy(recentFrames, sortedFrames, sampleCount);
            FrameTimeStats.Summarize(sortedFrames, sampleCount, out float low, out _);
            readout.Append("   <color=#FFFFFF99>1% LOW ").Append(low.ToString("0")).Append("</color>");
        }
#if UNITY_EDITOR || DEVELOPMENT_BUILD
        if (!GamePrewarmer.Ready) readout.Append("   <color=#FFFFFF99>WARMING</color>");
#endif
        if (GameSettings.HasAdaptiveVideo) readout.Append("   <color=#FFFFFF99>RES ").Append(Mathf.RoundToInt(BrowserGraphics.RenderScale * 100f)).Append("%</color>");
        if (benchmarking)
        {
            double now = Time.realtimeSinceStartupAsDouble;
            readout.Append(!sampling ? $"\nBENCHMARK IN {Mathf.Max(0, Mathf.CeilToInt((float)(benchmarkStart - now)))}s (RESUME / WARMUP)" : $"\nBENCHMARK {Mathf.Max(0, Mathf.CeilToInt((float)(benchmarkSeconds - (now - benchmarkStart))))}s");
        }
        else if (Time.realtimeSinceStartup < resultUntil)
            readout.Append(lastCancellation != null ? "\nBENCHMARK CANCELLED" : "\nBENCHMARK COMPLETE — RESULTS IN SETTINGS");
        text.text = readout.ToString();
        frames = 0;
        elapsed = slowest = 0f;
    }
}
