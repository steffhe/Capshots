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
public class BrowserGraphics : MonoBehaviour
{
    public const float MinScale = 0.6f;
    private const float Step = 0.1f;
    private const float Window = 1f;               // Seconds of frames per measurement
    private const int GoodWindowsToRaise = 4;

    // The resolution the world is drawn at, as a share of the screen's
    public static float RenderScale { get; private set; } = 1f;

    private static BrowserGraphics instance;

    private UniversalRenderPipelineAsset lightened;
    private int settingsRevision = -1;
    private int lastQuality = -1;
    private float ceiling = 1f;
    private float budget = 1f / 60f;
    private bool adaptive = true;
    // Restore authored camera settings after each render context: newly created viewmodel,
    // death and replay cameras copy these values, so never leave a disabled value on the source.
    private readonly List<UniversalAdditionalCameraData> suppressedPost = new List<UniversalAdditionalCameraData>(8);
    private int renderDepth;
    private float elapsed;
    private int frames;
    private bool skipWindow;
    private int goodWindows;

    // After lowering the resolution: whether the next measurement should show it helped
    private bool checkDrop;
    private float scaleBeforeDrop, frameBeforeDrop;
    // No lowering until then (the processor is the limit), or no raising until then (the
    // last raise was too much). Each wait doubles every time it's needed again, up to a few minutes.
    private float noDropUntil, noRaiseUntil, lastRaise = -100f;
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
        RenderPipelineManager.beginContextRendering += OnBeginContext;
        RenderPipelineManager.endContextRendering += OnEndContext;
    }

    private void OnDisable()
    {
        SceneManager.sceneLoaded -= OnSceneLoaded;
        Application.focusChanged -= OnFocusChanged;
        RenderPipelineManager.beginCameraRendering -= OnBeginCamera;
        RenderPipelineManager.beginContextRendering -= OnBeginContext;
        RenderPipelineManager.endContextRendering -= OnEndContext;
        RestorePost();
        renderDepth = 0;
    }

    private void Update()
    {
        int quality = QualitySettings.GetQualityLevel();
        if (QualitySettings.renderPipeline is UniversalRenderPipelineAsset asset && (asset != lightened || quality != lastQuality))
        {
            Lighten(asset);
            lightened = asset;
            lastQuality = quality;
            settingsRevision = -1;
        }
        if (settingsRevision != GameSettings.BrowserVideoRevision)
        {
            settingsRevision = GameSettings.BrowserVideoRevision;
            ceiling = GameSettings.BrowserScale * 0.01f;
            int limit = GameSettings.BrowserFrameLimit;
            // Unity Web's native (-1) uses browser pacing; explicit limits are best effort.
            QualitySettings.vSyncCount = 0;
            Application.targetFrameRate = limit;
            budget = 1f / (limit > 0 ? Mathf.Min(limit, GameSettings.BrowserTarget) : GameSettings.BrowserTarget);
            adaptive = GameSettings.BrowserAdaptive;
            ResetMeasurements();
            SetScale(ceiling);
        }
        if (adaptive && Application.isFocused && !GamePrewarmer.MapWarmupPending) Adapt();
        else { elapsed = 0f; frames = 0; checkDrop = false; goodWindows = 0; }
    }

    #region Lighter settings

    private static void Lighten(UniversalRenderPipelineAsset asset)
    {
        int quality = QualitySettings.GetQualityLevel();
        asset.shadowDistance = Mathf.Min(asset.shadowDistance, quality == 0 ? 20f : quality == 1 ? 30f : 40f);
        asset.shadowCascadeCount = quality >= 2 ? Mathf.Min(asset.shadowCascadeCount, 2) : 1;
        asset.mainLightShadowmapResolution = Mathf.Min(asset.mainLightShadowmapResolution, quality == 0 ? 512 : quality == 1 ? 1024 : 2048);
    }

    // Soft shadows are set on each light: make the scene's hard
    private void OnSceneLoaded(Scene scene, LoadSceneMode mode)
    {
        ResetMeasurements();
        SetScale(ceiling);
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
        if (GameSettings.BrowserPostProcessing) return;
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
        if (!data.renderPostProcessing) return;
        suppressedPost.Add(data);
        data.renderPostProcessing = false;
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
    }

    // FXAA costs much less than SMAA. Done as each camera draws, so cameras made later count too
    // (the gun's camera, the death camera, the awards stage).
    private static void OnBeginCamera(ScriptableRenderContext context, Camera camera)
    {
        if (camera.TryGetComponent(out UniversalAdditionalCameraData data) && data.antialiasing == AntialiasingMode.SubpixelMorphologicalAntiAliasing)
        {
            data.antialiasing = AntialiasingMode.FastApproximateAntialiasing;
        }
    }

    #endregion

    #region Adaptive resolution

    private void OnFocusChanged(bool focused) => ResetMeasurements();

    private void ResetMeasurements()
    {
        elapsed = 0f;
        frames = goodWindows = 0;
        checkDrop = false;
        skipWindow = true;
        noDropUntil = noRaiseUntil = 0f;
        lastRaise = -100f;
        raiseWait = 10f;
        dropWait = 30f;
    }

    private void Adapt()
    {
        float dt = Time.unscaledDeltaTime;
        // A hitch (loading, the tab coming back) says nothing about the usual frame time
        if (dt <= 0f || !float.IsFinite(dt) || dt > 0.25f) { elapsed = 0f; frames = goodWindows = 0; checkDrop = false; skipWindow = true; return; }
        elapsed += dt;
        frames++;
        if (elapsed < Window) return;

        float frame = elapsed / frames;
        elapsed = 0f;
        frames = 0;
        // The first measurement after a change includes the change itself
        if (skipWindow) { skipWindow = false; return; }

        float now = Time.unscaledTime;

        if (checkDrop)
        {
            checkDrop = false;
            // Not even 5% faster: the graphics aren't the limit, so take the sharper picture back
            if (frame > frameBeforeDrop * 0.95f)
            {
                SetScale(scaleBeforeDrop);
                noDropUntil = now + dropWait;
                dropWait = Mathf.Min(dropWait * 2f, 300f);
                return;
            }
        }

        if (frame > budget * 1.15f)
        {
            goodWindows = 0;
            if (RenderScale <= MinScale + 0.001f || now < noDropUntil) return;
            // A raise that didn't hold: wait longer before the next one
            if (now - lastRaise < Window * 4f)
            {
                noRaiseUntil = now + raiseWait;
                raiseWait = Mathf.Min(raiseWait * 2f, 120f);
            }
            scaleBeforeDrop = RenderScale;
            frameBeforeDrop = frame;
            checkDrop = true;
            SetScale(RenderScale - Step);
        }
        else if (frame < budget * 1.06f)
        {
            if (RenderScale >= ceiling - 0.001f || now < noRaiseUntil) return;
            if (++goodWindows < GoodWindowsToRaise) return;
            goodWindows = 0;
            lastRaise = now;
            SetScale(RenderScale + Step);
        }
        else goodWindows = 0;
    }

    private void SetScale(float scale)
    {
        RenderScale = Mathf.Clamp(Mathf.Round(scale * 20f) / 20f, MinScale, ceiling);
        if (lightened != null) lightened.renderScale = RenderScale;
        skipWindow = true;
    }

    #endregion
}
