using System;
using System.Collections;
using System.Collections.Generic;
using System.Threading.Tasks;
using Unity.Profiling;
using UnityEngine;

// Local presentation only. The shared queue starts with the game, behind the loading screen before the menu
// first opens (BeforeMenu), and finishes before joining a session. Scene-local effects are prepared separately; no Fusion objects are spawned here.
public sealed class GamePrewarmer : MonoBehaviour
{
    private static GamePrewarmer instance;
    private static readonly HashSet<InfectedKind> warmedInfected = new HashSet<InfectedKind>();
    private readonly TaskCompletionSource<bool> completed = new TaskCompletionSource<bool>();
    private static readonly ProfilerMarker StepMarker = new ProfilerMarker("Capshots.Warmup.Step");
    private string stage = "SHARED ASSETS";
    private bool waiting;
    // The next steps need a rendered frame between them
    private bool paced;
    // Work per frame behind the loading screen, where only its spinner has to keep moving
    private const double CoveredBudget = 0.03;
    private readonly List<(Mesh mesh, Material material)> samples = new List<(Mesh, Material)>();

    public static bool Ready => instance != null && instance.completed.Task.IsCompleted;
    internal static int WarmupFailures { get; private set; }
    internal static float SharedWarmupSeconds { get; private set; }
    internal static float MapWarmupSeconds { get; private set; }
    internal static int MapWarmupSteps { get; private set; }
    internal static bool MapWarmupPending { get; private set; }

    public static void Begin()
    {
        if (instance != null) return;
        GameObject root = new GameObject("Game Prewarmer");
        DontDestroyOnLoad(root);
        instance = root.AddComponent<GamePrewarmer>();
        instance.StartCoroutine(instance.RunSafely());
    }

    public static async Task BeforeMatch()
    {
        Begin();
        GamePrewarmer warmup = instance;
        if (warmup.completed.Task.IsCompleted) return;
        warmup.waiting = true;
        if (LoadingScreen.Visible) LoadingScreen.SetStatus("PREPARING " + warmup.stage);
        await warmup.completed.Task;
        if (LoadingScreen.Visible) LoadingScreen.SetStatus("CONNECTING / LOADING MAP");
        warmup.waiting = false;
    }

    // Until the queue is done, or for 'longest' seconds
    public static IEnumerator BeforeMenu(float longest)
    {
        Begin();
        GamePrewarmer warmup = instance;
        warmup.waiting = true;
        warmup.Stage(warmup.stage);
        float giveUp = Time.realtimeSinceStartup + longest;
        while (!Ready && Time.realtimeSinceStartup < giveUp) yield return null;
        warmup.waiting = false;
    }

    private void Stage(string name)
    {
        stage = name;
        if (waiting && LoadingScreen.Visible) LoadingScreen.SetStatus("PREPARING " + name);
    }

    private static void Step(Action work)
    {
        // Procedural visuals use UnityEngine.Random for cosmetic variation. Don't perturb
        // the live game's random stream while a scene-local warmup runs.
        UnityEngine.Random.State random = UnityEngine.Random.state;
        try { using (StepMarker.Auto()) work(); }
        catch (Exception e) { WarmupFailures++; Debug.LogWarning("Capshots warmup step skipped: " + e.Message); }
        finally { UnityEngine.Random.state = random; }
    }

    private IEnumerator RunSafely()
    {
        IEnumerator routine = Run();
        double frameStarted = Time.realtimeSinceStartupAsDouble;
        try
        {
            while (Advance(routine))
            {
                if (waiting && !paced && LoadingScreen.Visible && Time.realtimeSinceStartupAsDouble - frameStarted < CoveredBudget) continue;
                yield return null;
                frameStarted = Time.realtimeSinceStartupAsDouble;
            }
        }
        finally { (routine as IDisposable)?.Dispose(); completed.TrySetResult(true); }
    }

    private IEnumerator Run()
    {
        // Let the menu paint before any synthesis or mesh construction.
        yield return null;
        float started = Time.realtimeSinceStartup;
        Stage("WEAPONS");
        foreach (GunDesign.Shape shape in Enum.GetValues(typeof(GunDesign.Shape)))
        {
            Step(() => GunParts.MeshOf(shape));
            Step(() => GunParts.WeaponMesh(shape));
            yield return null;
        }
        foreach (GunParts.Cut cut in Enum.GetValues(typeof(GunParts.Cut)))
        {
            Step(() => GunParts.ProfileMesh(cut));
            yield return null;
        }
        foreach (GunDesign.Finish finish in Enum.GetValues(typeof(GunDesign.Finish)))
        {
            Step(() => GunParts.MaterialOf(finish));
            Step(() => GunParts.FinishMaterial(finish, GameSettings.GunFinish));
            yield return null;
        }
        // Every gun finish's pattern texture is drawn on the CPU too
        for (int skin = 0; skin < GunFinishes.Count; skin++)
        {
            int id = skin;
            Step(() => GunParts.FinishMaterial(GunDesign.Finish.Graphite, id, true, true));
            yield return null;
        }
        // Drone skins: their pattern textures are drawn on the CPU, so not mid-match when a drone first wears one
        for (int skin = 1; skin < DroneSkins.Count; skin++)
        {
            int id = skin;
            Step(() => DroneBody.SkinShellMaterial(id));
            Step(() => DroneBody.SkinTrimMaterial(id));
            yield return null;
        }
        Stage("COMBAT AUDIO");
        IEnumerator playerAudio = PlayerSounds.Prewarm();
        while (Advance(playerAudio)) yield return null;
        Step(CapshotBurst.Prewarm);
        yield return null;
        Step(() => { var clip = KillSpark.ZapClip(); });
        yield return null;
        Step(() => { var clip = PlasmaSounds.Hum; });
        yield return null;
        Step(() => { var clip = PlasmaSounds.Stick; });
        yield return null;
        Step(() => { var clip = PlasmaSounds.Throw; });
        yield return null;
        Step(() => { var clip = PlasmaSounds.Boom; });
        yield return null;
        IEnumerator audio = GameSfx.Prewarm();
        while (Advance(audio)) yield return null;
        Stage("DRONE VISUALS");
        Player prefab = Resources.Load<GameObject>("Player")?.GetComponent<Player>();
        if (prefab != null)
        {
            // Use the actual standing dimensions; cache keys include the face size and combined mesh
            // transforms. (Crouching bends the standing drone, see Player.ApplyCrouchVisuals.) Never
            // instantiate the networked player prefab itself.
            IEnumerator standing = WarmPose(prefab.standingCollider, prefab.standingColliderHead);
            while (Advance(standing)) yield return null;
        }
        Stage("WORLD EFFECTS");
        paced = true;
        IEnumerator effects = WarmWorldEffects();
        while (Advance(effects)) yield return null;
        paced = false;
        Stage("MAP SCENERY");
        // The menu uses the standard lunar surface; Containment's large opening is a
        // second deterministic mesh. In built players both normally load baked assets.
        Step(() => MoonSurface.GetMesh(new Vector2(70f, 60f)));
        yield return null;
        // The maps' surface textures, or the map load has to draw them all in one go
        foreach (string kind in MapSurface.Kinds)
        {
            string surface = kind;
            Step(() => { if (MapSurface.Supported) MapSurface.Detail(surface); });
            yield return null;
        }
        Step(() => DayClouds.Texture());
        yield return null;
        Step(() => GunFlash.FlareMesh());
        yield return null;
        Stage("GRAPHICS");
        paced = true;
        IEnumerator graphics = GraphicsWarmup.WarmCaptured();
        while (Advance(graphics)) yield return null;
        // Captured variants can be shipped in Resources/CapshotsWarmup. Only warm the curated
        // collection, not all shaders (large memory and load-time cost on phones/browser).
        ShaderVariantCollection variants = Resources.Load<ShaderVariantCollection>("CapshotsWarmup");
        if (variants != null)
        {
            while (!variants.isWarmedUp)
            {
                bool done = true;
                Step(() => done = variants.WarmUpProgressively(8));
                if (done) break;
                yield return null;
            }
        }
        // Also issue real draws with common meshes/materials; a collection alone cannot
        // guarantee graphics pipeline creation on Vulkan and D3D12.
        IEnumerator render = RenderSamples();
        while (Advance(render)) yield return null;
        samples.Clear();
        paced = false;
        Stage("AWARD ICONS");
        for (int i = 0; i < 6; i++)
        {
            int icon = i;
            Step(() => { var sprite = UITheme.AwardSymbol(icon); });
            yield return null;
        }
        Stage("MUSIC");
        IEnumerator menuMusic = MenuAudio.BuildMusic();
        while (Advance(menuMusic)) yield return null;
        IEnumerator music = MatchMusic.PrewarmShared();
        while (Advance(music)) yield return null;
        SharedWarmupSeconds = Time.realtimeSinceStartup - started;
#if UNITY_EDITOR || DEVELOPMENT_BUILD
        Debug.Log($"Capshots shared warmup completed in {Time.realtimeSinceStartup - started:F2}s ({WarmupFailures} skipped steps)");
#endif
    }

    private static bool Advance(IEnumerator routine)
    {
        try { using (StepMarker.Auto()) return routine.MoveNext(); }
        catch (Exception e) { WarmupFailures++; Debug.LogWarning("Capshots warmup iterator skipped: " + e.Message); return false; }
    }

    private static GameObject CopyVisual(GameObject source, Transform parent)
    {
        GameObject go = new GameObject(source.name);
        go.transform.SetParent(parent, false);
        go.transform.position = parent.position + source.transform.position;
        go.transform.rotation = source.transform.rotation;
        go.transform.localScale = source.transform.lossyScale;
        MeshFilter filter = source.GetComponent<MeshFilter>();
        if (filter != null) go.AddComponent<MeshFilter>().sharedMesh = filter.sharedMesh;
        Renderer renderer = source.GetComponent<Renderer>();
        if (renderer != null) go.AddComponent<MeshRenderer>().sharedMaterials = renderer.sharedMaterials;
        return go;
    }

    private IEnumerator WarmPose(GameObject bodySource, GameObject headSource)
    {
        if (bodySource == null || headSource == null) yield break;
        GameObject root = new GameObject("Warmup visual");
        root.transform.SetParent(transform, false);
        root.SetActive(false);
        GameObject body = CopyVisual(bodySource, root.transform);
        GameObject head = CopyVisual(headSource, root.transform);
        DroneBody drone = null;
        Step(() => drone = DroneBody.Dress(body.transform, head.transform, Color.white, face: GameSettings.Face, skin: GameSettings.DroneSkin));
        yield return null;
        if (drone != null)
        {
            CollectSamples(root);
            for (int face = 0; face < Faces.Count; face++)
            {
                int id = face;
                Step(() => drone.SetFace(id));
                yield return null;
            }
        }
        // Keep the default/bot hats and current cosmetic ready without building every rare
        // cosmetic on low-memory devices. All shared meshes remain in their existing caches.
        var hats = new HashSet<int> { GameSettings.Hat, Hats.GoldenCap };
        for (int hat = 0; hat < Hats.Count; hat++)
            if (Hats.IsUnlocked(hat, BotLogic.MaxBotLevel)) hats.Add(hat);
        foreach (int hat in hats)
        {
            Step(() =>
            {
                PlayerCap cap = PlayerCap.Attach(head.transform, Color.white, false, hat);
                if (cap != null)
                {
                    CollectSamples(cap.gameObject);
                    Destroy(cap.gameObject);
                }
            });
            yield return null;
        }
        Destroy(root);
    }

    // These are actual visual builders, not a dummy mesh with the same shader. A private
    // render target exercises line/trail/sprite layouts as well as lit and transparent meshes.
    private IEnumerator WarmWorldEffects()
    {
        if (SystemInfo.graphicsDeviceType == UnityEngine.Rendering.GraphicsDeviceType.Null) yield break;
        var go = new GameObject("Effect warmup camera");
        go.transform.SetParent(transform, false);
        Vector3 origin = new Vector3(0f, 10000f, 0f);
        go.transform.SetPositionAndRotation(origin + new Vector3(0f, 4f, -7f), Quaternion.Euler(23f, 0f, 0f));
        Camera camera = go.AddComponent<Camera>();
        camera.enabled = false;
        camera.cullingMask = 1 << 31;
        camera.orthographic = true;
        camera.orthographicSize = 4f;
        camera.nearClipPlane = .1f;
        camera.farClipPlane = 30f;
        camera.clearFlags = CameraClearFlags.SolidColor;
        camera.backgroundColor = Color.black;
        camera.allowMSAA = false;
        RenderTexture target = null;
        GameObject sample = null;
        try
        {
            target = RenderTexture.GetTemporary(128,128,24);
            camera.targetTexture = target;
            camera.enabled = true;
            for (int kind = 0; kind < 6; kind++)
            {
                Step(() =>
                {
                    switch (kind)
                    {
                        case 0:
                            sample = CapPickup.Create(1,origin,-1,Hats.Cap,Color.cyan,15f,false,origin,stationary:true).gameObject;
                            break;
                        case 1:
                            sample = CapPickup.Create(-100,origin,-1,Hats.GoldenCap,Color.yellow,float.PositiveInfinity,false,origin,stationary:true).gameObject;
                            break;
                        case 2:
                            sample = HeistBaseView.Create(transform,origin,Color.cyan).gameObject;
                            break;
                        case 3:
                            var grenade = PlasmaGrenade.CreateReplay(origin + Vector3.up,Color.cyan);
                            sample = grenade.gameObject;
                            grenade.SampleReplay(origin + Vector3.up, Vector3.forward * 10f, 2f, .025f, -1f, 1f);
                            break;
                        case 4:
                            var blast = PlasmaBlast.SpawnReplay(origin + Vector3.up,Color.cyan);
                            sample = blast.gameObject;
                            blast.StepVisual(.04f);
                            break;
                        default:
                            sample = new GameObject("Ribbon warmup");
                            sample.transform.position = origin + Vector3.up;
                            TrailRenderer trail = HoverVisuals.CapFlightTrail(sample.transform,Color.cyan);
                            trail.emitting = false;
                            for (int i = 0; i < 8; i++) trail.AddPosition(sample.transform.position + new Vector3(i * .25f - 1f, Mathf.Sin(i*.5f)*.2f,0f));
                            var lineObject = new GameObject("Warmup beam");
                            lineObject.transform.SetParent(sample.transform,false);
                            var line = lineObject.AddComponent<LineRenderer>();
                            line.sharedMaterial = HoverVisuals.RibbonMaterial();
                            line.positionCount = 2;
                            line.SetPosition(0,origin + Vector3.up*1.5f + Vector3.left);
                            line.SetPosition(1,origin + Vector3.up*1.5f + Vector3.right);
                            line.startWidth = line.endWidth = .08f;
                            break;
                    }
                    if (sample == null) return;
                    sample.transform.SetParent(transform,true);
                    foreach (Transform child in sample.GetComponentsInChildren<Transform>(true)) child.gameObject.layer = 31;
                    foreach (MonoBehaviour behavior in sample.GetComponentsInChildren<MonoBehaviour>(true)) behavior.enabled = false;
                    foreach (Light light in sample.GetComponentsInChildren<Light>(true)) light.cullingMask = 1 << 31;
                    CollectSamples(sample);
                });
                yield return null;
                if (sample != null) { sample.SetActive(false); Destroy(sample); sample = null; }
                yield return null;
            }
        }
        finally
        {
            if (sample != null) { sample.SetActive(false); Destroy(sample); }
            camera.enabled = false;
            camera.targetTexture = null;
            if (target != null) RenderTexture.ReleaseTemporary(target);
            Destroy(go);
        }
    }

    private void CollectSamples(GameObject root)
    {
        foreach (MeshFilter filter in root.GetComponentsInChildren<MeshFilter>(true))
        {
            MeshRenderer renderer = filter.GetComponent<MeshRenderer>();
            if (renderer == null) continue;
            foreach (Material material in renderer.sharedMaterials) AddSample(filter.sharedMesh, material);
        }
    }

    private void AddSample(Mesh mesh, Material material)
    {
        if (mesh == null || material == null) return;
        // Bound the sample set; one representative mesh per material is sufficient for the
        // common vertex layout. Additional map-specific variants still need capture.
        foreach (var sample in samples) if (sample.material == material && sample.mesh == mesh) return;
        if (samples.Count < 64) samples.Add((mesh, material));
    }

    private IEnumerator RenderSamples()
    {
        if (SystemInfo.graphicsDeviceType == UnityEngine.Rendering.GraphicsDeviceType.Null) yield break;
        Mesh box = GunParts.MeshOf(GunDesign.Shape.Box);
        foreach (GunDesign.Finish finish in Enum.GetValues(typeof(GunDesign.Finish)))
            AddSample(box, GunParts.MaterialOf(finish));
        AddSample(GunParts.WeaponMesh(GunDesign.Shape.Chamfer), GunParts.FinishMaterial(GunDesign.Finish.Graphite));
        AddSample(box, Resources.Load<Material>("ProtectionGhost"));
        AddSample(box, Resources.Load<Material>("MapGlow"));
        AddSample(box, HoverVisuals.RibbonMaterial());
        AddSample(box, HoverVisuals.PoolMaterial());
        if (SoftSprites.SharedMaterial() != null) AddSample(box, SoftSprites.SharedMaterial());
        AddSample(box, InfectedFx.SharedMaterial());
        AddSample(CapshotBurst.StarMesh(), DroneBody.GlowMaterial);
        if (samples.Count == 0) yield break;

        // Camera renders only to a small target, far above the menu. No listener, colliders,
        // gameplay scripts or network objects are created. Draws target only this camera.
        GameObject go = new GameObject("Shader warmup camera");
        go.transform.SetParent(transform, false);
        go.transform.position = new Vector3(0f, 10000f, 0f);
        Camera camera = go.AddComponent<Camera>();
        camera.enabled = false;
        camera.cullingMask = 1 << 31;
        camera.orthographic = true;
        camera.orthographicSize = 2f;
        camera.nearClipPlane = 0.1f;
        camera.farClipPlane = 20f;
        camera.clearFlags = CameraClearFlags.SolidColor;
        camera.backgroundColor = Color.black;
        camera.allowMSAA = false;
        RenderTexture target = null;
        try
        {
            target = RenderTexture.GetTemporary(128, 128, 24);
            camera.targetTexture = target;
            camera.enabled = true;
            for (int start = 0; start < samples.Count; start += 9)
            {
                for (int i = start; i < Mathf.Min(start + 9, samples.Count); i++)
                {
                    var sample = samples[i];
                    if (sample.mesh == null || sample.material == null) continue;
                    int slot = i - start;
                    Vector3 position = camera.transform.position + new Vector3(slot % 3 - 1, slot / 3 - 1, 5f);
                    float scale = 0.8f / Mathf.Max(0.01f, sample.mesh.bounds.size.magnitude);
                    Matrix4x4 matrix = Matrix4x4.TRS(position - sample.mesh.bounds.center * scale, Quaternion.identity, Vector3.one * scale);
                    Graphics.DrawMesh(sample.mesh, matrix, sample.material, 31, camera);
                }
                yield return null;
            }
        }
        finally
        {
            camera.enabled = false;
            camera.targetTexture = null;
            if (target != null) RenderTexture.ReleaseTemporary(target);
            Destroy(go);
        }
    }

    private static Manager mapOwner;
    private static int mapGeneration;
    internal static float PeakMapSliceMs { get; private set; }
    internal static int LiveMapSlices { get; private set; }
    internal static int MapWarmupBatches { get; private set; }

    // Unity can abandon a coroutine during a scene unload. An old manager must never
    // clear the next map's pending flag or leave adaptive rendering disabled in the menu.
    internal static void CancelMapWarmup(Manager owner)
    {
        if (!ReferenceEquals(mapOwner, owner)) return;
        mapGeneration++;
        mapOwner = null;
        MapWarmupPending = false;
    }

    public static IEnumerator PrepareMapEffects(bool outbreak)
    {
        float started = Time.realtimeSinceStartup;
        int generation = ++mapGeneration;
        mapOwner = Manager.Instance;
        MapWarmupSeconds = PeakMapSliceMs = 0f;
        LiveMapSlices = MapWarmupBatches = 0;
        MapWarmupPending = true;
        MapWarmupSteps = 0;
        var work = PrepareMapEffectsCore(outbreak);
        int deferred = 0;
        try
        {
            while (generation == mapGeneration)
            {
                // A late join must not block the host or delay player input. Defer low-priority
                // allocations on slow live frames, but guarantee eventual progress.
                if (Manager.Instance != null && Manager.Instance.CountsForSummary &&
                    Time.unscaledDeltaTime > .025f && deferred++ < 3)
                { yield return null; continue; }
                deferred = 0;
                double before = Time.realtimeSinceStartupAsDouble;
                bool more = Advance(work);
                PeakMapSliceMs = Mathf.Max(PeakMapSliceMs, (float)((Time.realtimeSinceStartupAsDouble - before) * 1000d));
                if (!more) break;
                if (Manager.Instance != null && Manager.Instance.CountsForSummary) LiveMapSlices++;
                MapWarmupSteps++;
                yield return null;
            }
        }
        finally
        {
            (work as IDisposable)?.Dispose();
            if (generation == mapGeneration)
            {
                mapOwner = null;
                MapWarmupSeconds = Time.realtimeSinceStartup - started;
                MapWarmupPending = false;
#if UNITY_EDITOR || DEVELOPMENT_BUILD
                Debug.Log($"Capshots map warmup: {MapWarmupSteps} steps / {MapWarmupSeconds:F2}s / {WarmupFailures} total skipped steps");
#endif
            }
        }
    }

    private static IEnumerator PrepareMapEffectsCore(bool outbreak)
    {
        GameSfx.PrepareWorldPool();
        GameObject mark = Resources.Load<GameObject>("Bullethole");
        // Spawn flashes are used as soon as bodies arrive. Prime them before lower-priority
        // decal capacity. Round-robin the independent pools to avoid a long serial backlog.
        var queues = new List<IEnumerator>
        {
            WarpFlash.Prewarm(), KillSpark.Prewarm(), ShotEffects.Prewarm(mark),
            CapshotBurst.PrewarmPool(), PlasmaBlast.PrewarmPool(), PlasmaGrenade.PrewarmProjectiles(), CapPickup.PrewarmPool(), DeadPlayer.Prewarm(), DeadPlayer.PrewarmReplay(),
            ShotEffects.PrepareMapSurfaces(), OfficeGlass.PrewarmRendering()
        };
        if (!outbreak) queues.Add(KillReplayView.PrewarmShelf());
        try
        {
            while (queues.Count > 0)
            {
                // Never advance one pool twice in a frame. During deployment share a
                // soft 1 ms budget across up to three independent batches.
                double sliceStart = Time.realtimeSinceStartupAsDouble;
                int batches = 0;
                for (int i = 0; i < queues.Count;)
                {
                    if (!Advance(queues[i]))
                    {
                        (queues[i] as IDisposable)?.Dispose();
                        queues.RemoveAt(i);
                    }
                    else i++;
                    MapWarmupBatches++;
                    if (++batches >= 3 || Time.realtimeSinceStartupAsDouble - sliceStart >= .001 ||
                        Time.unscaledDeltaTime > .025f || Manager.Instance == null || Manager.Instance.CountsForSummary)
                    {
                        yield return null;
                        batches = 0;
                        sliceStart = Time.realtimeSinceStartupAsDouble;
                    }
                }
                if (batches > 0) yield return null;
            }
        }
        finally
        {
            foreach (IEnumerator queue in queues) (queue as IDisposable)?.Dispose();
        }
        IEnumerator stage = WarmStageLook();
        while (Advance(stage)) yield return null;
        if (!outbreak) yield break;
        IEnumerator visuals = PrepareInfectedVisuals();
        while (Advance(visuals)) yield return null;
    }

    // The award and Play of the Game stages draw with the map's fog off and their own unshadowed
    // lights. A browser compiles those shader versions the first time they're drawn, a 100+ ms cut
    // into the stage, so a dressed drone, its cap and the stage materials are drawn that way once
    // here, in the map's own lighting. The drone then goes on the replay shelf for later use.
    // Skipped on a late join into a live match, where it would be a hitch of its own.
    private static IEnumerator WarmStageLook()
    {
        if (SystemInfo.graphicsDeviceType == UnityEngine.Rendering.GraphicsDeviceType.Null) yield break;
        if (Manager.Instance == null || Manager.Instance.CountsForSummary) yield break;
        var root = new GameObject("Stage look warmup");
        Vector3 origin = new Vector3(40f, 3000f, 0f);
        root.transform.position = origin;
        RenderTexture target = null;
        bool fog = RenderSettings.fog;
        Transform body = null;
        try
        {
            KillReplayView.DressedDrone(root.transform, "Standing", Color.cyan, false, GameSettings.Hat, 0, out body, out _);
            Mesh box = GunParts.MeshOf(GunDesign.Shape.Box);
            Material[] stageMaterials = { DroneBody.ShellMaterial, DroneBody.GlowMaterial };
            for (int i = 0; i < stageMaterials.Length; i++)
            {
                var part = new GameObject("Stage material");
                part.transform.SetParent(root.transform, false);
                part.transform.localPosition = new Vector3(i * 1.2f - .6f, -.6f, 0f);
                part.AddComponent<MeshFilter>().sharedMesh = box;
                part.AddComponent<MeshRenderer>().sharedMaterial = stageMaterials[i];
            }
            var lights = new List<Light>();
            void AddLight(LightType type, Quaternion rotation, Vector3 offset)
            {
                var go = new GameObject("Stage light");
                go.transform.SetParent(root.transform, false);
                go.transform.SetLocalPositionAndRotation(offset, rotation);
                Light light = go.AddComponent<Light>();
                light.type = type;
                light.shadows = LightShadows.None;
                light.range = 12f;
                light.enabled = false;
                lights.Add(light);
            }
            AddLight(LightType.Directional, Quaternion.Euler(38f, 18f, 0f), Vector3.zero);
            AddLight(LightType.Directional, Quaternion.Euler(25f, 200f, 0f), Vector3.zero);
            AddLight(LightType.Spot, Quaternion.Euler(60f, 0f, 0f), new Vector3(0f, 5f, -2.5f));
            AddLight(LightType.Point, Quaternion.identity, new Vector3(0f, 1f, -1f));

            var camGo = new GameObject("Stage look camera");
            camGo.transform.SetParent(root.transform, false);
            camGo.transform.SetLocalPositionAndRotation(new Vector3(0f, 1f, -5f), Quaternion.Euler(3f, 0f, 0f));
            Camera camera = camGo.AddComponent<Camera>();
            camera.enabled = false;
            camera.nearClipPlane = .1f;
            camera.farClipPlane = 40f;
            camera.clearFlags = CameraClearFlags.SolidColor;
            camera.backgroundColor = Color.black;
            camera.useOcclusionCulling = false;
            UnityEngine.Rendering.Universal.CameraExtensions.GetUniversalAdditionalCameraData(camera).renderPostProcessing = true;
            // The drone dresses itself over a frame (DroneBody, PlayerCap)
            yield return null;
            target = RenderTexture.GetTemporary(128, 128, 24);
            var request = new UnityEngine.Rendering.Universal.UniversalRenderPipeline.SingleCameraRequest { destination = target };
            if (!UnityEngine.Rendering.RenderPipeline.SupportsRenderRequest(camera, request)) yield break;
            // Synchronous, so no other camera ever draws without fog or under these lights
            RenderSettings.fog = false;
            foreach (Light light in lights) light.enabled = true;
            Step(() => UnityEngine.Rendering.RenderPipeline.SubmitRenderRequest(camera, request));
            foreach (Light light in lights) light.enabled = false;
            RenderSettings.fog = fog;
        }
        finally
        {
            RenderSettings.fog = fog;
            if (body != null) KillReplayView.ShelveSpareDrone(body);
            UnityEngine.Object.Destroy(root);
            if (target != null) RenderTexture.ReleaseTemporary(target);
        }
    }

    // Warm only static procedural visual caches for an Outbreak party, not scene-local
    // pools, AI or the destination scene itself. The map still prepares missing kinds.
    public static IEnumerator PrepareLobbyInfectedVisuals(LobbyRoom room)
    {
        yield return new WaitForSecondsRealtime(1f);
        IEnumerator visuals = PrepareInfectedVisuals();
        int deferred = 0;
        try
        {
            while (room != null && room.Active && LobbyRoom.IsScene)
            {
                if (MenuDialog.IsOpen || LoadingScreen.Visible || room.State.countdown >= 0)
                { yield return null; continue; }
                if (Time.unscaledDeltaTime > .025f && deferred++ < 8)
                { yield return null; continue; }
                deferred = 0;
                if (!Advance(visuals)) break;
                yield return null;
            }
        }
        finally { (visuals as IDisposable)?.Dispose(); }
    }

    private static IEnumerator PrepareInfectedVisuals()
    {
        GameObject prefab = Resources.Load<GameObject>("Infected Drone");
        Transform shellSource = prefab != null ? prefab.transform.Find("Body") : null;
        Transform headSource = prefab != null ? prefab.transform.Find("Head") : null;
        if (shellSource == null || headSource == null) yield break;
        foreach (InfectedKind kind in Enum.GetValues(typeof(InfectedKind)))
        {
            if (kind == InfectedKind.EnergyNode || warmedInfected.Contains(kind)) continue;
            GameObject root = new GameObject("Infected visual warmup");
            root.SetActive(false);
            GameObject shell = CopyVisual(shellSource.gameObject, root.transform);
            GameObject head = CopyVisual(headSource.gameObject, root.transform);
            // InfectedLook uses local scale, not lossy scale, for its cached geometry.
            shell.transform.localScale = shellSource.localScale;
            head.transform.localScale = headSource.localScale;
            int failuresBefore = WarmupFailures;
            Step(() =>
            {
                if (kind == InfectedKind.PatientZero)
                {
                    shell.transform.localPosition += Vector3.up * 0.35f;
                    head.transform.localPosition += Vector3.up * 0.75f;
                }
                InfectedDrone.ApplyVisualShape(shell.transform, head.transform, kind);
                DroneBody.Dress(shell.transform, head.transform, Color.white, true, false, Faces.Glitch);
                PlayerCap.Attach(head.transform, Color.white);
                InfectedLook.Prewarm(kind, shell.transform.localScale, 0.5f * head.transform.localScale.x);
            });
            Destroy(root);
            if (WarmupFailures == failuresBefore) warmedInfected.Add(kind);
            yield return null;
        }
    }

    private void OnDestroy()
    {
        completed.TrySetResult(false);
        if (instance == this) instance = null;
    }
}
