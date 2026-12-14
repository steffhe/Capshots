using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.SceneManagement;

// Keeps the browser version's frame rate up. Browsers draw through WebGL, which costs more than the
// Windows build's graphics, and when frames are slow the browser queues them up, which delays
// the mouse. Only the browser build uses this; the Windows build looks as before.
//
// Browser quality presets use bounded hard shadows and FXAA instead of SMAA anti-aliasing.
// The changes are made to the loaded copies of the settings, never saved to the project.
//
// Adaptive resolution targets the selected frame rate, lowering the world scale to 60% at most;
// the user-selected scale is its ceiling, or a fixed value when adaptive resolution is disabled.
// Menus and the HUD are drawn at full resolution either way. If a lower resolution doesn't help
// (the processor is the limit, not the graphics), it goes back up and stops trying for a while.
// Raising counts stable windows without resetting on GC or isolated-hitch windows (only slow
// windows reset), and a raise that turns out too much is undone exactly, never overshot by a
// bigger drop, so failed raise attempts cannot ratchet the scale downward.
public class BrowserGraphics : MonoBehaviour
{
    public const float MinScale = 0.6f;
    private const float Window = .75f;
    private const float DownStep = .10f, UpStep = .05f;
    private const int GoodWindowsToRaise = 16, ProbeWindows = 3;
    private const float RaiseTrial = 8f;

    // The resolution the world is drawn at, as a share of the screen's
    public static float RenderScale { get; private set; } = 1f;

    private static BrowserGraphics instance;

    private UniversalRenderPipelineAsset lightened;
    private int settingsRevision = -1;
    private int lastQuality = -1;
    private float ceiling = 1f;
    private float budget = 1f / 60f;
    private bool adaptive = true;
    private int width, height, refreshHz, limitApplied = -2, shadowApplied = -1;
    private float nextRefreshPoll;
    private bool supportsMsaa2, supportsMsaa4, msaaChecked;
    public static int AppliedMsaa => instance != null && instance.lightened != null ? instance.lightened.msaaSampleCount : 1;
    public static bool MsaaChecked => instance != null && instance.msaaChecked;
    public static bool SupportsMsaa2 => instance != null && instance.supportsMsaa2;
    public static bool SupportsMsaa4 => instance != null && instance.supportsMsaa4;
    public static int SupportedMsaa(int requested) => BrowserPerformanceRules.ResolveMsaa(requested, SupportsMsaa2, SupportsMsaa4);
    private bool suspended, overridesHooked, browserVisible = true;
    private Volume reducedBloom;
    private VolumeProfile reducedBloomProfile;
    public static int EffectiveGoal { get; private set; } = 60;
    public static int RefreshEstimate => instance != null ? instance.refreshHz : 0;
    // Restore authored camera settings after each render context: newly created viewmodel,
    // death and replay cameras copy these values, so never leave a disabled value on the source.
    private readonly List<UniversalAdditionalCameraData> suppressedPost = new List<UniversalAdditionalCameraData>(8);
    private readonly List<(UniversalAdditionalCameraData data, AntialiasingMode mode)> suppressedAA = new List<(UniversalAdditionalCameraData, AntialiasingMode)>(8);
    private int renderDepth;
    private float elapsed, cappedElapsed;
    private int frames, lateFrames, hitchFrames;
    private double previousFrameTime;
    private int gcAtWindow, probeSamples, targetApplied;
    private float probePressure, probeDeadline;
    private int lowers, raises, rollbacks, isolatedHitches, gcWindows;
    private string lastDecision = "none";
    public static int LowerCount => instance != null ? instance.lowers : 0;
    public static int RaiseCount => instance != null ? instance.raises : 0;
    public static int RollbackCount => instance != null ? instance.rollbacks : 0;
    public static int HitchCount => instance != null ? instance.isolatedHitches : 0;
    public static int GcWindowCount => instance != null ? instance.gcWindows : 0;
    public static string LastDecision => instance != null ? instance.lastDecision : "not active";
    private bool skipWindow;
    private int goodWindows, slowWindows;

    // After lowering the resolution: whether the next measurement should show it helped
    private bool checkDrop;
    private float scaleBeforeDrop, pressureBeforeDrop;
    // No lowering until then (the processor is the limit), or no raising until then (the
    // last raise was too much). Each wait doubles every time it's needed again, up to a few minutes.
    private float noDropUntil, noRaiseUntil, lastRaise = -100f;
    private float scaleBeforeRaise;
    private float raiseWait = 10f;
    private float dropWait = 30f;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
    private static void Create()
    {
        if (!Browser.IsBrowser || instance != null) return;
        var go = new GameObject("Browser Graphics");
        DontDestroyOnLoad(go);
        instance = go.AddComponent<BrowserGraphics>();
    }

    private void OnEnable()
    {
        SceneManager.sceneLoaded += OnSceneLoaded;
        Application.focusChanged += OnFocusChanged;
        RenderPipelineManager.beginCameraRendering += OnBeginCamera;

    }

    private void OnDisable()
    {
        SceneManager.sceneLoaded -= OnSceneLoaded;
        Application.focusChanged -= OnFocusChanged;
        RenderPipelineManager.beginCameraRendering -= OnBeginCamera;
        SetOverrideHooks(false);
        if (reducedBloom != null) reducedBloom.enabled = false;
    }

    private void Update()
    {
        float now = Time.unscaledTime;
        bool viewportChanged = width != Screen.width || height != Screen.height;
        if (viewportChanged)
        {
            width = Screen.width;
            height = Screen.height;
            ResetMeasurements();
        }
        if (now >= nextRefreshPoll)
        {
            nextRefreshPoll = now + 2f;
            refreshHz = Browser.RefreshEstimate;
            browserVisible = Browser.IsVisible;
        }

        int quality = QualitySettings.GetQualityLevel();
        bool pipelineChanged = QualitySettings.renderPipeline is UniversalRenderPipelineAsset current && (current != lightened || quality != lastQuality);
        if (pipelineChanged)
        {
            lightened = (UniversalRenderPipelineAsset)QualitySettings.renderPipeline;
            // Recheck on quality/pipeline change; HDR support may differ between assets.
            CheckMsaaSupport(lightened);
            lastQuality = quality;
            shadowApplied = -1;
            limitApplied = -2;
        }

        if (settingsRevision != GameSettings.BrowserVideoRevision || pipelineChanged)
        {
            bool first = settingsRevision < 0;
            settingsRevision = GameSettings.BrowserVideoRevision;
            float oldCeiling = ceiling;
            bool oldAdaptive = adaptive;
            ceiling = GameSettings.BrowserScale * 0.01f;
            adaptive = GameSettings.BrowserAdaptive;
            float nextScale = BrowserPerformanceRules.SelectScale(RenderScale, ceiling, first, oldAdaptive, adaptive);
            if (first || !Mathf.Approximately(nextScale, RenderScale))
                SetScale(nextScale);
            else if (pipelineChanged && lightened != null)
                lightened.renderScale = RenderScale;
            if (first || oldCeiling != ceiling || oldAdaptive != adaptive || pipelineChanged) ResetMeasurements();

            if (lightened != null)
            {
                int samples = SupportedMsaa(GameSettings.BrowserMsaa);
                if (lightened.msaaSampleCount != samples) lightened.msaaSampleCount = samples;
            }

            int shadow = GameSettings.BrowserShadows;
            if (lightened != null && shadow != shadowApplied)
            {
                Lighten(lightened, shadow);
                shadowApplied = shadow;
                ResetMeasurements();
            }
            targetApplied = GameSettings.BrowserTarget;
            int limit = GameSettings.BrowserFrameLimit;
            if (limit != limitApplied)
            {
                QualitySettings.vSyncCount = 0;
                Application.targetFrameRate = limit;
                limitApplied = limit;
                ResetMeasurements();
            }
            SetReducedBloom(GameSettings.BrowserPostMode == 1);
            SetOverrideHooks(!GameSettings.BrowserPostProcessing || !GameSettings.BrowserFxaa);
            // A changed effect budget may make the GPU faster. Re-probe without losing the learned scale.
            ResetMeasurements();
        }
        int goal = FrameTimeStats.EffectiveRefreshGoal(targetApplied, refreshHz, limitApplied);
        if (goal != EffectiveGoal)
        {
            EffectiveGoal = goal;
            budget = 1f / goal;
            ResetMeasurements();
        }

        bool shouldSuspend = !adaptive || !Application.isFocused || !browserVisible || GamePrewarmer.MapWarmupPending || !GamePrewarmer.Ready || (Manager.Instance != null && (Pause.paused || Manager.Instance.Ending || Manager.Instance.MatchOver));
        if (shouldSuspend != suspended) { suspended = shouldSuspend; ResetMeasurements(); }
        if (!suspended) Adapt();
    }

    #region Lighter settings

    // Probe representative colour/depth render targets, not every frame. This is a conservative
    // capability check, not a guarantee of the sample count on every URP camera target.
    private void CheckMsaaSupport(UniversalRenderPipelineAsset asset)
    {
        supportsMsaa2 = supportsMsaa4 = false;
        try
        {
            supportsMsaa2 = SupportsTargetSamples(2, RenderTextureFormat.Default) &&
                (!asset.supportsHDR || SupportsTargetSamples(2, RenderTextureFormat.DefaultHDR));
            supportsMsaa4 = SupportsTargetSamples(4, RenderTextureFormat.Default) &&
                (!asset.supportsHDR || SupportsTargetSamples(4, RenderTextureFormat.DefaultHDR));
        }
        catch (System.Exception)
        {
            // Some WebGL backends cannot answer the query. Fail safely rather than allocate
            // speculative multisampled render targets or overwrite the saved preference.
            supportsMsaa2 = supportsMsaa4 = false;
        }
        msaaChecked = true;
    }

    private static bool SupportsTargetSamples(int samples, RenderTextureFormat format)
    {
        var descriptor = new RenderTextureDescriptor(64, 64, format, 24)
        {
            msaaSamples = samples,
            useMipMap = false,
            autoGenerateMips = false
        };
        return SystemInfo.GetRenderTextureSupportedMSAASampleCount(descriptor) >= samples;
    }

    private static void Lighten(UniversalRenderPipelineAsset asset, int quality)
    {
        asset.shadowDistance = quality == 0 ? 20f : quality == 1 ? 30f : 40f;
        asset.shadowCascadeCount = quality >= 2 ? 2 : 1;
        asset.mainLightShadowmapResolution = quality == 0 ? 512 : quality == 1 ? 1024 : 2048;
    }

    private void SetReducedBloom(bool enabled)
    {
        if (enabled && reducedBloom == null)
        {
            reducedBloom = gameObject.AddComponent<Volume>();
            reducedBloom.isGlobal = true;
            reducedBloom.priority = 100000f;
            reducedBloomProfile = ScriptableObject.CreateInstance<VolumeProfile>();
            var bloom = reducedBloomProfile.Add<Bloom>(false);
            bloom.intensity.Override(0f);
            reducedBloom.sharedProfile = reducedBloomProfile;
        }
        if (reducedBloom != null) reducedBloom.enabled = enabled;
    }

    private void OnDestroy()
    {
        if (reducedBloomProfile != null) Destroy(reducedBloomProfile);
        if (instance == this) instance = null;
    }

    private void SetOverrideHooks(bool enabled)
    {
        if (overridesHooked == enabled) return;
        overridesHooked = enabled;
        if (enabled)
        {
            RenderPipelineManager.beginContextRendering += OnBeginContext;
            RenderPipelineManager.endContextRendering += OnEndContext;
        }
        else
        {
            RenderPipelineManager.beginContextRendering -= OnBeginContext;
            RenderPipelineManager.endContextRendering -= OnEndContext;
            RestorePost();
            renderDepth = 0;
        }
    }

    // Soft shadows are set on each light: make the scene's hard
    private void OnSceneLoaded(Scene scene, LoadSceneMode mode)
    {
        ResetMeasurements();
        foreach (GameObject root in scene.GetRootGameObjects())
        {
            foreach (Light light in root.GetComponentsInChildren<Light>(true))
            {
                if (light.shadows == LightShadows.Soft) light.shadows = LightShadows.Hard;
            }
        }
    }

    // Set the override before URP evaluates the entire camera stack (including the viewmodel).
    private void OnBeginContext(ScriptableRenderContext context, List<Camera> cameras)
    {
        renderDepth++;
        for (int i = 0; i < cameras.Count; i++)
        {
            Camera camera = cameras[i];
            if (camera == null || !camera.TryGetComponent(out UniversalAdditionalCameraData data)) continue;
            SuppressPost(data);
            if (data.renderType != CameraRenderType.Base) continue;
            var stack = data.cameraStack;
            if (stack == null) continue;
            for (int j = 0; j < stack.Count; j++)
                if (stack[j] != null && stack[j].TryGetComponent(out UniversalAdditionalCameraData overlay)) SuppressPost(overlay);
        }
    }

    private void SuppressPost(UniversalAdditionalCameraData data)
    {
        if (!GameSettings.BrowserPostProcessing && data.renderPostProcessing)
        {
            suppressedPost.Add(data);
            data.renderPostProcessing = false;
        }
        if (!GameSettings.BrowserFxaa && data.antialiasing != AntialiasingMode.None)
        {
            suppressedAA.Add((data, data.antialiasing));
            data.antialiasing = AntialiasingMode.None;
        }
    }

    private void OnEndContext(ScriptableRenderContext context, List<Camera> cameras)
    {
        if (renderDepth > 0) renderDepth--;
        if (renderDepth == 0) RestorePost();
    }

    private void RestorePost()
    {
        foreach (var data in suppressedPost)
            if (data != null) data.renderPostProcessing = true;
        suppressedPost.Clear();
        foreach (var entry in suppressedAA)
            if (entry.data != null) entry.data.antialiasing = entry.mode;
        suppressedAA.Clear();
    }

    // FXAA costs much less than SMAA. Done as each camera draws, so cameras made later count too
    // (the gun's camera, the death camera, the awards stage).
    private static void OnBeginCamera(ScriptableRenderContext context, Camera camera)
    {
        if (GameSettings.BrowserFxaa && camera.TryGetComponent(out UniversalAdditionalCameraData data) && data.antialiasing == AntialiasingMode.SubpixelMorphologicalAntiAliasing)
        {
            data.antialiasing = AntialiasingMode.FastApproximateAntialiasing;
        }
    }

    #endregion

    #region Adaptive resolution

    private void OnFocusChanged(bool focused) => ResetMeasurements();

    private void ResetMeasurements()
    {
        ClearWindow();
        previousFrameTime = Time.realtimeSinceStartupAsDouble;
        gcAtWindow = System.GC.CollectionCount(0);
        goodWindows = slowWindows = 0;
        checkDrop = false;
        probeSamples = 0;
        probePressure = 0f;
        skipWindow = true;
        noDropUntil = noRaiseUntil = 0f;
        lastRaise = -100f;
        raiseWait = dropWait = 10f;
    }

    private void ClearWindow()
    {
        elapsed = cappedElapsed = 0f;
        frames = lateFrames = hitchFrames = 0;
    }

    private void Adapt()
    {
        double stamp = Time.realtimeSinceStartupAsDouble;
        float dt = (float)(stamp - previousFrameTime);
        previousFrameTime = stamp;
        if (dt <= 0f || !float.IsFinite(dt)) return;
        float now = Time.unscaledTime;
        // Count missed refreshes, but limit the influence of isolated long stalls.
        elapsed += dt;
        cappedElapsed += Mathf.Min(dt, budget * 2f);
        frames++;
        if (dt > budget * 1.20f) lateFrames++;
        if (dt > budget * 3f) hitchFrames++;
        if (elapsed < Window) return;

        int sampledFrames = frames;
        float mean = cappedElapsed / frames;
        float late = lateFrames / (float)frames;
        float hitches = hitchFrames / (float)frames;
        int gc = System.GC.CollectionCount(0);
        bool collected = gc != gcAtWindow;
        gcAtWindow = gc;
        if (collected) gcWindows++;
        if (hitchFrames > 0 && hitches < .12f) isolatedHitches += hitchFrames;
        ClearWindow();
        if (skipWindow) { skipWindow = false; return; }

        float pressure = BrowserPerformanceRules.FramePressure(mean / budget, late, hitches);
        bool overloaded = BrowserPerformanceRules.ShouldLower(mean / budget, late, hitches, collected, lastQuality == 0);
        bool stable = BrowserPerformanceRules.StableWindow(mean / budget, late, hitches, collected);
        if (checkDrop)
        {
            // Do not judge a scale change from a single noisy or GC-heavy window.
            if (!collected && hitches < .12f)
            {
                probePressure += pressure;
                probeSamples++;
            }
            if (probeSamples < ProbeWindows && now < probeDeadline) return;
            checkDrop = false;
            if (probeSamples >= ProbeWindows && overloaded && probePressure / probeSamples >= pressureBeforeDrop - .06f)
            {
                SetScale(scaleBeforeDrop);
                rollbacks++;
                lastDecision = "probe did not improve frame pressure";
                noDropUntil = now + dropWait;
                dropWait = Mathf.Min(dropWait * 2f, 60f);
                goodWindows = slowWindows = 0;
                return;
            }
        }

        if (overloaded)
        {
            goodWindows = 0;
            bool severe = sampledFrames >= 8 &&
                BrowserPerformanceRules.SevereWindow(mean / budget, late, hitches, collected);
            if (++slowWindows < 2 && !severe) return;
            slowWindows = 0;
            if (now - lastRaise < RaiseTrial && scaleBeforeRaise < RenderScale)
            {
                // The last raise was too much: return to the scale that was stable, without probing.
                SetScale(scaleBeforeRaise);
                lastRaise = -100f;
                noRaiseUntil = now + raiseWait;
                raiseWait = Mathf.Min(raiseWait * 2f, 120f);
                lowers++;
                lastDecision = "raise undone (frames slowed)";
                return;
            }
            if (RenderScale <= MinScale + .001f || now < noDropUntil) return;
            scaleBeforeDrop = RenderScale;
            pressureBeforeDrop = pressure;
            probePressure = 0f;
            probeSamples = 0;
            probeDeadline = now + 6f;
            checkDrop = true;
            SetScale(RenderScale - DownStep);
            lowers++;
            lastDecision = severe ? "severe sustained pressure" : "sustained late frames / frame pressure";
            noRaiseUntil = Mathf.Max(noRaiseUntil, now + 12f);
        }
        else if (stable)
        {
            slowWindows = 0;
            if (RenderScale >= ceiling - .001f || now < noRaiseUntil) { goodWindows = 0; return; }
            if (++goodWindows < GoodWindowsToRaise) return;
            goodWindows = 0;
            lastRaise = now;
            scaleBeforeRaise = RenderScale;
            SetScale(RenderScale + UpStep);
            raises++;
            lastDecision = "stable recovery";
        }
        // GC or isolated hitches: neither evidence for nor against headroom; keep the count.
        else slowWindows = 0;
    }

    private void SetScale(float scale)
    {
        RenderScale = Mathf.Clamp(Mathf.Round(scale * 20f) / 20f, MinScale, ceiling);
        if (lightened != null) lightened.renderScale = RenderScale;
        skipWindow = true;
        ClearWindow();
    }

    #endregion
}
