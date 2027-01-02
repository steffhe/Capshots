using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.SceneManagement;

// Applies the Video page's resolution and effect settings, and keeps the frame rate up with adaptive resolution
// and cosmetic reductions. Runs in every build (GameSettings.HasAdaptiveVideo), never in the editor.
//
// Browsers and phones use bounded hard shadows and FXAA instead of SMAA anti-aliasing. Desktop builds keep
// soft shadows, longer shadow distances and SMAA, and adapt only when the player switches that on.
// The changes are made to the loaded copies of the settings, never saved to the project.
//
// Adaptive resolution targets the selected frame rate (Auto: 60 FPS). Short of 60 FPS it gives up effects first and only
// then lowers the world scale, to 60% at most, so the picture stays sharp as long as it can;
// the user-selected scale is its ceiling, or a fixed value when adaptive resolution is disabled.
// Menus and the HUD are drawn at full resolution either way. If a lower resolution doesn't help
// (the processor is the limit, not the graphics), it goes back up and stops trying for a while.
// Raising counts stable windows (6 s of them; up to 5% late frames; windows with clear headroom count double
// and then raise a double step)
// without resetting on GC or isolated-freeze windows (only irregular or slow windows reset), and a raise that turns out too much is undone exactly, never overshot by a
// bigger drop, so failed raise attempts cannot ratchet the scale downward.
//
// The effects step down below the player's settings (post-processing, shadows, particles, then
// shadows off; BrowserPerformanceRules), judged against 60 FPS at most so a 120 Hz screen doesn't cost
// the shadows: between 60 and a higher goal the player chose only the resolution gives way. They come back one step at a
// time, after the resolution, once frames are steady (7.5 s a step); a step that slows frames again is undone. Nothing is
// saved, and changing a video setting starts again from the player's own choices. Replays (a death's kill cam, an
// objective's) are not learned from, like a pause: a short heavier scene would otherwise turn effects off and on around each one.
public class BrowserGraphics : MonoBehaviour
{
    public const float MinScale = 0.6f;
    private const float Window = .75f;
    private const float DownStep = .10f, UpStep = .05f;
    // Stable windows before the resolution goes up a step (6 s), and before an effect comes back (7.5 s)
    private const int GoodWindowsToRaise = 8, EffectWindowsToRaise = 10, ProbeWindows = 3;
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
    private int width, height, refreshHz, limitApplied = -2, shadowApplied = int.MinValue;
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
    // The player's video settings after automatic effect reductions (shadows -1 = off)
    public static int EffectivePost => instance != null && instance.effectsApplied ? instance.post : GameSettings.BrowserPostMode;
    public static int EffectiveParticles => instance != null && instance.effectsApplied ? instance.particles : GameSettings.BrowserParticles;
    public static int EffectiveShadows => instance != null && instance.shadowApplied != int.MinValue ? instance.shadowApplied : GameSettings.BrowserShadows;
    public static int EffectStep => instance != null ? instance.effectStep : 0;
    private int effectStep, effectStepBefore, post = 2, particles = 2;
    private float effectRaiseAt = -100f, noEffectRaiseUntil, nextEffectDrop, effectRaiseWait = 20f;
    private float cappedEffectElapsed;
    private int lateEffectFrames, effectHitchFrames, effectGoodWindows;
    private bool effectsApplied;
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
        if (!GameSettings.HasAdaptiveVideo || instance != null) return;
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
            refreshHz = Browser.IsBrowser ? Browser.RefreshEstimate : Mathf.RoundToInt((float)Screen.currentResolution.refreshRateRatio.value);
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
            shadowApplied = int.MinValue;
            limitApplied = -2;
        }

        if (settingsRevision != GameSettings.BrowserVideoRevision || pipelineChanged)
        {
            bool first = settingsRevision < 0;
            // The player changed a video setting: start again from their own choices
            if (settingsRevision != GameSettings.BrowserVideoRevision)
            {
                effectStep = 0;
                effectRaiseAt = -100f;
                noEffectRaiseUntil = 0f;
                effectRaiseWait = 20f;
            }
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

            ApplyEffects();
            targetApplied = GameSettings.BrowserTarget > 0 ? GameSettings.BrowserTarget : FrameTimeStats.AutoGoal;
            int limit = GameSettings.FrameLimit;
            if (limit != limitApplied)
            {
                if (Browser.IsBrowser)
                {
                    QualitySettings.vSyncCount = 0;
                    Application.targetFrameRate = limit;
                }
                limitApplied = limit;
                ResetMeasurements();
            }
            // A changed effect budget may make the GPU faster. Re-probe without losing the learned scale.
            ResetMeasurements();
        }
        // Native mobile frame pacing rounds down to a display refresh divisor.
        int goal = !GameSettings.HasFrameRate
            ? FrameTimeStats.EffectiveRefreshGoal(targetApplied, refreshHz, limitApplied)
            : refreshHz > 0 ? refreshHz / Mathf.Max(1, Mathf.CeilToInt((float)refreshHz / GameSettings.FrameRate)) : GameSettings.FrameRate;
        if (GameSettings.HasFrameRate && targetApplied > 0) goal = Mathf.Min(goal, targetApplied);
        if (goal != EffectiveGoal)
        {
            EffectiveGoal = goal;
            budget = 1f / goal;
            ResetMeasurements();
        }

        bool shouldSuspend = !adaptive || !Application.isFocused || !browserVisible || GamePrewarmer.MapWarmupPending || !GamePrewarmer.Ready || (Manager.Instance != null && (Pause.paused || Manager.Instance.Ending || Manager.Instance.MatchOver || Manager.Instance.ShowingReplay));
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

    private void ApplyEffects()
    {
        BrowserPerformanceRules.EffectiveEffects(effectStep, GameSettings.BrowserPostMode, GameSettings.BrowserShadows,
            GameSettings.BrowserParticles, out post, out int shadow, out particles);
        effectsApplied = true;
        if (lightened != null && shadow != shadowApplied)
        {
            Lighten(lightened, shadow);
            shadowApplied = shadow;
        }
        SetReducedBloom(post == 1);
        SetOverrideHooks(post == 0 || !GameSettings.BrowserFxaa);
    }

    private void SetEffectStep(int step, string decision)
    {
        if (step == effectStep) return;
        effectStep = step;
        ApplyEffects();
        lastDecision = decision;
        skipWindow = true;
        ClearWindow();
    }

    // Shadows -1 is off: no shadow distance, so URP skips the shadow caster pass
    private static void Lighten(UniversalRenderPipelineAsset asset, int quality)
    {
        if (GameSettings.IsDesktop)
        {
            // Low, High and Ultra as in their own pipeline assets; always their two cascades
            asset.shadowDistance = quality < 0 ? 0f : quality == 0 ? 30f : quality == 1 ? 40f : quality == 2 ? 50f : 90f;
            asset.mainLightShadowmapResolution = quality <= 0 ? 1024 : quality <= 2 ? 2048 : 4096;
            // Half the assets' 1: soft shadows multiply it by 2.5 or more, which shrank thin ledges until
            // their shadows broke up. Less than this and sunlit walls start to shade themselves.
            asset.shadowNormalBias = 0.5f;
            return;
        }
        asset.shadowDistance = quality < 0 ? 0f : quality == 0 ? 20f : quality == 1 ? 30f : 40f;
        asset.shadowCascadeCount = quality >= 2 ? 2 : 1;
        asset.mainLightShadowmapResolution = quality <= 0 ? 512 : quality == 1 ? 1024 : 2048;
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

    // Soft shadows are set on each light: make the scene's hard, except on desktop
    private void OnSceneLoaded(Scene scene, LoadSceneMode mode)
    {
        ResetMeasurements();
        if (GameSettings.IsDesktop) return;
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
        if (post == 0 && data.renderPostProcessing)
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

    // FXAA costs much less than SMAA, which desktop keeps. Done as each camera draws, so cameras made later count too
    // (the gun's camera, the death camera, the awards stage).
    private static void OnBeginCamera(ScriptableRenderContext context, Camera camera)
    {
        if (!GameSettings.IsDesktop && GameSettings.BrowserFxaa && camera.TryGetComponent(out UniversalAdditionalCameraData data) && data.antialiasing == AntialiasingMode.SubpixelMorphologicalAntiAliasing)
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
        goodWindows = slowWindows = effectGoodWindows = 0;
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
        elapsed = cappedElapsed = cappedEffectElapsed = 0f;
        frames = lateFrames = hitchFrames = lateEffectFrames = effectHitchFrames = 0;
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
        // Effects are only given up to reach 60 FPS, even when the screen asks for more
        float effectBudget = Mathf.Max(budget, 1f / 60f);
        cappedEffectElapsed += Mathf.Min(dt, effectBudget * 2f);
        if (dt > effectBudget * 1.20f) lateEffectFrames++;
        if (dt > effectBudget * 3f) effectHitchFrames++;
        bool dropBlocked = RenderScale <= MinScale + .001f || now < noDropUntil;
        if (elapsed < Window)
        {
            // Test a partial window only for a sustained run of late frames.
            // Never shorten a baseline, a recovery probe or a post-change settle.
            if (elapsed < Window * .5f || frames < 10 || skipWindow || checkDrop ||
                (dropBlocked && lateEffectFrames == 0) ||
                hitchFrames != 0 || lateFrames * 4 < frames * 3 ||
                !BrowserPerformanceRules.SevereWindow(cappedElapsed / frames / budget,
                    lateFrames / (float)frames, 0f, System.GC.CollectionCount(0) != gcAtWindow)) return;
        }

        int ordinaryLateFrames = lateFrames - hitchFrames;
        int sampledFrames = frames;
        float mean = cappedElapsed / frames;
        float late = lateFrames / (float)frames;
        float hitches = hitchFrames / (float)frames;
        float effectRatio = cappedEffectElapsed / frames / effectBudget;
        float effectLate = lateEffectFrames / (float)frames;
        float effectHitches = effectHitchFrames / (float)frames;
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
        bool effectsOverloaded = BrowserPerformanceRules.ShouldLower(effectRatio, effectLate, effectHitches, collected, lastQuality == 0);
        bool effectsStable = BrowserPerformanceRules.StableWindow(effectRatio, effectLate, effectHitches, collected);
        if (!checkDrop && now - effectRaiseAt < RaiseTrial && effectsOverloaded && effectStepBefore > effectStep)
        {
            // The restored effect was too much: put the reduction back and wait longer next time
            SetEffectStep(effectStepBefore, "effect restore undone (frames slowed)");
            effectRaiseAt = -100f;
            noEffectRaiseUntil = now + effectRaiseWait;
            effectRaiseWait = Mathf.Min(effectRaiseWait * 2f, 240f);
            return;
        }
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

        // Advance once per observation, including windows that miss a high refresh goal.
        bool atCeiling = RenderScale >= ceiling - .001f;
        bool mayRecover = effectStep > 0 && now >= noEffectRaiseUntil && now >= noRaiseUntil;
        effectGoodWindows = BrowserPerformanceRules.EffectRecoveryWindows(effectGoodWindows,
            mayRecover && effectsStable, stable, atCeiling, dropBlocked);
        if (effectGoodWindows >= EffectWindowsToRaise)
        {
            RestoreEffect(now);
            return;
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
            // Effects go first, one step every couple of seconds (at once while badly overloaded); the resolution
            // only when none are left
            int lower = effectsOverloaded ? BrowserPerformanceRules.NextEffectStep(effectStep, 1, GameSettings.BrowserPostMode,
                GameSettings.BrowserShadows, GameSettings.BrowserParticles) : effectStep;
            if (lower != effectStep)
            {
                if (now < nextEffectDrop && !severe) return;
                SetEffectStep(lower, "effects lowered");
                nextEffectDrop = now + 2f;
                noEffectRaiseUntil = Mathf.Max(noEffectRaiseUntil, now + 20f);
                return;
            }
            if (dropBlocked) return;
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
            if (atCeiling || now < noRaiseUntil)
            {
                goodWindows = 0;
                return;
            }
            bool headroom = BrowserPerformanceRules.HeadroomWindow(mean / budget, late, hitches, collected);
            goodWindows += headroom ? 2 : 1;
            if (goodWindows < GoodWindowsToRaise) return;
            goodWindows = 0;
            lastRaise = now;
            scaleBeforeRaise = RenderScale;
            // Clear headroom right now: a double step (a raise that proves too much is still undone exactly)
            SetScale(Mathf.Min(ceiling, RenderScale + (headroom ? UpStep * 2f : UpStep)));
            raises++;
            lastDecision = "stable recovery";
        }
        // A window with a single freeze (a respawn, a replay starting) or a GC pauses the count without
        // losing it; only a stretch of irregular frames (more late ones than a stable window allows) restarts it
        else
        {
            slowWindows = 0;
            if (!collected && ordinaryLateFrames > Mathf.Max(1f, sampledFrames * BrowserPerformanceRules.StableLateFraction)) goodWindows = 0;
        }
    }

    private void RestoreEffect(float now)
    {
        effectGoodWindows = 0;
        effectStepBefore = effectStep;
        effectRaiseAt = now;
        SetEffectStep(BrowserPerformanceRules.NextEffectStep(effectStep, -1, GameSettings.BrowserPostMode,
            GameSettings.BrowserShadows, GameSettings.BrowserParticles), "effects restored (stable)");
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
