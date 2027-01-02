// Bounded, local-only match and Outbreak combat history. Detailed counters run only during Performance Lab.
using System.Collections.Generic;
using Unity.Profiling;
using Unity.Profiling.LowLevel.Unsafe;
using UnityEngine;
using UnityEngine.Rendering;

public partial class FpsCounter
{
    private struct Intervals
    {
        public int frames, spikes, stalls;
        public double ms;
        public float worst, worstAt;
        public bool worstGc;

        // Records when the worst frame came (seconds into the window) and whether a garbage
        // collection ran in it, to tell first-use hitches from collections
        public void Add(float duration, bool gc = false)
        {
            if (duration > worst) { worst = duration; worstAt = (float)(ms / 1000d); worstGc = gc; }
            frames++;
            ms += duration;
            if (duration > 1000f / 30f) spikes++;
            if (duration > 50f) stalls++;
        }

        public override string ToString() => frames == 0 || ms <= 0d ? "no samples" :
            $"{ms / 1000d:0.0}s, {1000d * frames / ms:0.0} FPS, {worst:0.0} ms max at {worstAt:0.0}s{(worstGc ? " (GC)" : "")}, {spikes} over 33 ms, {stalls} over 50 ms";
    }

    private struct CombatSample
    {
        public int wave, peakInfected;
        public Intervals timing;

        public override string ToString() =>
            $"wave/objective {wave}, peak {peakInfected} infected, {timing}";
    }

    private struct MatchSample
    {
        public string scene, role;
        public int number, players, quality, width, height, warmFrames;
        public long managed, allocated;
        public float initialScale;
        public Intervals opening, following, replay, finish, awards;
        public CombatSample latest, busiest;
        public bool inCombat;

        public void RecordCombat(int wave, float duration, bool gc)
        {
            if (!inCombat || wave != latest.wave)
                latest = new CombatSample { wave = wave };
            inCombat = true;
            latest.peakInfected = Mathf.Max(latest.peakInfected, InfectedDrone.All.Count);
            latest.timing.Add(duration, gc);
            if (latest.peakInfected >= busiest.peakInfected) busiest = latest;
        }

        public override string ToString() =>
            $"\n#{number} {scene} {role} | {players} players | {width}x{height} Q{quality} {initialScale:P0} | start managed {managed / 1048576d:0.0} MiB, Unity allocated {allocated / 1048576d:0.0} MiB" +
            $"\nOpening: {opening} ({warmFrames} during warmup) | following: {following}\nDeath replay: {replay}\nMatch finish and highlights: {finish}\nAwards and highlight intro: {awards}" +
            (latest.timing.frames == 0 ? "" : $"\nOutbreak latest: {latest}\nOutbreak busiest: {busiest}");
    }

    private readonly MatchSample[] matches = new MatchSample[3];
    private int matchesStarted;
    private Manager observed;
    private int lastObservedFrame = -1;
    private double observedAt;
    private int observedGcCount;
    private Intervals lookDelay, pressDelay, touchFrames, controllerFrames;
    private int touchSwitches;
    private bool previousTouch;

    // Only sampled by Performance Lab. Controller activity can overlap touch UI.
    private void SampleControls(float ms)
    {
        bool touch = TouchControls.UsingTouch;
        if (previousTouch != touch) touchSwitches++;
        previousTouch = touch;
        if (touch) touchFrames.Add(ms);
        if (TouchControls.GamepadInUse()) controllerFrames.Add(ms);
    }
    private Counter draws, passes, mainThread, gcBytes, materials;
    private Counter textureBytes, meshBytes, graphicsBytes, audioBytes, profilerBytes, physicsBytes, objects;

    // Unity's own timers. Some contain others (the player loop holds all but the editor's), so they don't add up.
    private static readonly (string Label, string Marker)[] systemNames =
    {
        ("editor", "EditorLoop"), ("player loop", "PlayerLoop"), ("update", "BehaviourUpdate"),
        ("late update", "LateBehaviourUpdate"), ("physics", "Physics.Simulate"),
        ("canvases", "PostLateUpdate.PlayerUpdateCanvases"), ("audio", "AudioManager.Update"),
        ("waiting for graphics", "Gfx.WaitForPresentOnGfxThread"),
        ("waiting for last frame", "TimeUpdate.WaitForLastPresentationAndUpdateTime"),
    };
    private const int PlayerLoop = 1; // in systemNames
    private readonly Counter[] systems = new Counter[systemNames.Length];

    // The sample in steps of 10 seconds, to tell a cost that builds up from one that comes and goes
    private struct Step
    {
        public int frames, replay, timed;
        public double ms, game, cameras, renderThread, gpu;
        public long allocated;
    }
    private readonly Step[] steps = new Step[12];
    private readonly FrameTiming[] timing = new FrameTiming[1];

    // Every memory counter this Unity has, to name the ones that grew
    private readonly List<string> memoryNames = new List<string>();
    private Counter[] memory = new Counter[0];

    // The cel shading's cost test (F7 in the editor and development builds): a 60-second sample that leaves
    // out one part of the look at a time, to tell which one a cost or a leak comes from
    private static readonly (string Label, ToonLook.Part Off)[] partSteps =
    {
        ("all on", ToonLook.Part.None), ("no coloured outlines", ToonLook.Part.Outlines), ("no ink", ToonLook.Part.Ink),
        ("normal materials", ToonLook.Part.Materials), ("normal shading", ToonLook.Part.Shading), ("all off", ToonLook.Part.All),
    };
    private bool partTest;

    private double renderStarted, renderMs;
    // Camera drawing since the last sampled frame: the frame whose interval is being sampled (FpsCounter's
    // Update runs before that frame's rendering, so this is the previous frame's)
    private double frameCameraMs;
    private int renderFrames;
    private bool workloadChanged;
    private string role;
    private int botCount;

    private static string Role(Manager manager)
    {
        if (manager == null)
        {
            var room = LobbyRoom.Current;
            if (room != null && room.Active) return room.IsHost ? "lobby host" : "lobby client";
            return MenuScenery.Turnable ? "customize" : "menu";
        }
        var runner = NetworkSession.Runner;
        if (runner == null || !runner.IsRunning) return "loading";
        return runner.IsSinglePlayer ? "practice" : runner.IsServer ? "host" : "client";
    }

    private static int Participants(Manager manager, out int bots)
    {
        bots = 0;
        if (manager != null)
        {
            foreach (var player in manager.playerInfo)
                if (Manager.IsBotActor(player.actor)) bots++;
            return manager.playerInfo.Count;
        }
        var room = LobbyRoom.Current;
        if (room == null || !room.Active) return 0;
        var members = room.StageState.members;
        foreach (var member in members)
            if (LobbyRoom.IsBot(member)) bots++;
        return members.Length;
    }

    private void TrackMatch()
    {
        var manager = Manager.Instance;
        if (manager == null) { observed = null; return; }
        if (!Application.isFocused || NetworkSession.MobileInputSuspended || !Browser.IsVisible || Pause.paused || manager.InRange) { lastObservedFrame = -1; return; }
        double now = Time.realtimeSinceStartupAsDouble;
        if (manager != observed)
        {
            if (!manager.CountsForSummary) return;
            observed = manager;
            matchesStarted++;
            matches[(matchesStarted - 1) % matches.Length] = new MatchSample
            {
                number = matchesStarted, scene = manager.gameObject.scene.name + " / " + manager.mode,
                role = Role(manager), players = manager.playerInfo.Count,
                width = Screen.width, height = Screen.height, quality = QualitySettings.GetQualityLevel(),
                initialScale = BrowserGraphics.RenderScale, managed = System.GC.GetTotalMemory(false),
                allocated = UnityEngine.Profiling.Profiler.GetTotalAllocatedMemoryLong()
            };
            lastObservedFrame = -1;
        }
        float ms = (float)((now - observedAt) * 1000d);
        bool consecutive = lastObservedFrame == Time.frameCount - 1;
        observedAt = now;
        lastObservedFrame = Time.frameCount;
        int gcCount = System.GC.CollectionCount(0);
        bool gc = gcCount != observedGcCount;
        observedGcCount = gcCount;
        if (!consecutive || ms <= 0f || !float.IsFinite(ms)) return;
        ref MatchSample sample = ref matches[(matchesStarted - 1) % matches.Length];
        if (manager.ShowingAwards) sample.awards.Add(ms, gc);
        else if (manager.MatchOver && manager.ShowingReplay) sample.finish.Add(ms, gc);
        else if (manager.IsReplaying) sample.replay.Add(ms, gc);
        if (!manager.CountsForSummary) return;
        if (manager.Object != null && manager.Object.IsValid && manager.CoopCombatActive && !manager.IsReplaying)
            sample.RecordCombat(manager.OutbreakWave, ms, gc);
        else if (!manager.IsReplaying) sample.inCombat = false;
        if (sample.opening.ms < 15000d)
        {
            sample.opening.Add(ms, gc);
            if (GamePrewarmer.MapWarmupPending) sample.warmFrames++;
        }
        else if (sample.following.ms < 15000d) sample.following.Add(ms, gc);
    }

    private string MatchHistory()
    {
        if (matchesStarted == 0) return "";
        var report = new System.Text.StringBuilder("\nRecent matches (up to 15 active seconds per opening/following window)");
        for (int i = Mathf.Max(0, matchesStarted - matches.Length); i < matchesStarted; i++)
            report.Append(matches[i % matches.Length].ToString());
        return report.ToString();
    }

    // Sample to local camera pose, excluding device polling and presentation.
    internal static void ViewApplied(double started)
    {
        if (instance == null || !instance.sampling || started <= 0d) return;
        instance.lookDelay.Add((float)((Time.realtimeSinceStartupAsDouble - started) * 1000d));
    }

    // First latched action in each input packet, not the hardware event timestamp.
    internal static void PressSubmitted(double started)
    {
        if (instance == null || !instance.sampling || started < instance.benchmarkStart) return;
        instance.pressDelay.Add((float)((Time.realtimeSinceStartupAsDouble - started) * 1000d));
    }

    private struct Counter
    {
        private ProfilerRecorder recorder;
        private double sum;
        private long peak, first, last;
        private int count;

        public void Begin(ProfilerCategory category, string name)
        {
            this = default;
            try { recorder = ProfilerRecorder.StartNew(category, name, 1); }
            catch (System.ArgumentException) { /* Counter unavailable on this player. */ }
        }

        // One of Unity's timers, whichever category it's in
        public void Begin(string marker)
        {
            this = default;
            recorder = new ProfilerRecorder(marker, 1, ProfilerRecorderOptions.Default | ProfilerRecorderOptions.StartImmediately);
        }

        public void Read()
        {
            if (!recorder.Valid || recorder.Count == 0) return;
            long value = recorder.LastValue;
            sum += value;
            if (count == 0) first = value;
            last = value;
            peak = System.Math.Max(peak, value);
            count++;
        }

        public long Last => last;
        public long Grown => last - first;

        public string Result(double divisor = 1d) => count == 0 || peak == 0 ? "n/a" :
            $"{sum / count / divisor:0.00}/{peak / divisor:0.00}";

        // From the first sampled frame to the last, in MiB unless another divisor is given
        public string Growth(double divisor = 1048576d) => count == 0 || peak == 0 ? "n/a" : $"{first / divisor:0}>{last / divisor:0}";

        public void Stop()
        {
            if (recorder.Valid) recorder.Dispose();
            recorder = default;
        }
    }

    private void BeginCounters()
    {
        lookDelay = pressDelay = touchFrames = controllerFrames = default;
        previousTouch = TouchControls.UsingTouch;
        touchSwitches = 0;
        draws.Begin(ProfilerCategory.Render, "Draw Calls Count");
        ResetDrawSources();
        passes.Begin(ProfilerCategory.Render, "SetPass Calls Count");
        mainThread.Begin(ProfilerCategory.Internal, "Main Thread");
        materials.Begin(ProfilerCategory.Memory, "Material Count");
        gcBytes.Begin(ProfilerCategory.Memory, "GC Allocated In Frame");
        textureBytes.Begin(ProfilerCategory.Memory, "Texture Memory");
        meshBytes.Begin(ProfilerCategory.Memory, "Mesh Memory");
        graphicsBytes.Begin(ProfilerCategory.Memory, "Gfx Used Memory");
        audioBytes.Begin(ProfilerCategory.Memory, "Audio Used Memory");
        profilerBytes.Begin(ProfilerCategory.Memory, "Profiler Used Memory");
        physicsBytes.Begin(ProfilerCategory.Memory, "Physics Used Memory");
        objects.Begin(ProfilerCategory.Memory, "Object Count");
        for (int i = 0; i < systems.Length; i++) systems[i].Begin(systemNames[i].Marker);
        System.Array.Clear(steps, 0, steps.Length);
        var available = new List<ProfilerRecorderHandle>();
        ProfilerRecorderHandle.GetAvailable(available);
        memoryNames.Clear();
        foreach (ProfilerRecorderHandle handle in available)
        {
            ProfilerRecorderDescription counter = ProfilerRecorderHandle.GetDescription(handle);
            if (counter.UnitType == ProfilerMarkerDataUnit.Bytes && !memoryNames.Contains(counter.Name)) memoryNames.Add(counter.Name);
        }
        memory = new Counter[memoryNames.Count];
        for (int i = 0; i < memory.Length; i++) memory[i].Begin(memoryNames[i]);
        renderStarted = renderMs = frameCameraMs = 0d;
        renderFrames = 0;
        RenderPipelineManager.beginContextRendering += RenderBegan;
        RenderPipelineManager.endContextRendering += RenderEnded;
    }

    private void StopCounters()
    {
        draws.Stop();
        passes.Stop();
        mainThread.Stop();
        materials.Stop();
        gcBytes.Stop();
        textureBytes.Stop();
        meshBytes.Stop();
        graphicsBytes.Stop();
        audioBytes.Stop();
        profilerBytes.Stop();
        physicsBytes.Stop();
        objects.Stop();
        for (int i = 0; i < systems.Length; i++) systems[i].Stop();
        for (int i = 0; i < memory.Length; i++) memory[i].Stop();
        RenderPipelineManager.beginContextRendering -= RenderBegan;
        RenderPipelineManager.endContextRendering -= RenderEnded;
        if (partTest) ToonLook.Off = ToonLook.Part.None;
        partTest = false;
    }

    // Main-thread time spent drawing the cameras
    private void RenderBegan(ScriptableRenderContext context, List<Camera> cameras) => renderStarted = Time.realtimeSinceStartupAsDouble;

    private void RenderEnded(ScriptableRenderContext context, List<Camera> cameras)
    {
        if (renderStarted <= 0d) return;
        double ms = (Time.realtimeSinceStartupAsDouble - renderStarted) * 1000d;
        renderMs += ms;
        frameCameraMs += ms;
        steps[StepAt(Time.realtimeSinceStartupAsDouble - benchmarkStart)].cameras += ms;
        renderStarted = 0d;
    }

    private int StepAt(double age) => Mathf.Clamp((int)(age / 10d), 0, steps.Length - 1);

    private void ReadSystems(float ms, double age)
    {
        for (int i = 0; i < systems.Length; i++) systems[i].Read();
        for (int i = 0; i < memory.Length; i++) memory[i].Read();
        renderFrames++;
        int index = StepAt(age);
        if (partTest) ToonLook.Off = partSteps[Mathf.Min(index, partSteps.Length - 1)].Off;
        ref Step step = ref steps[index];
        step.frames++;
        step.ms += ms;
        step.game += systems[PlayerLoop].Last / 1e6;
        FrameTimingManager.CaptureFrameTimings();
        if (FrameTimingManager.GetLatestTimings(1, timing) > 0 && timing[0].gpuFrameTime > 0d)
        {
            step.timed++;
            step.renderThread += timing[0].cpuRenderThreadFrameTime;
            step.gpu += timing[0].gpuFrameTime;
        }
        step.allocated = UnityEngine.Profiling.Profiler.GetTotalAllocatedMemoryLong();
        if (benchmarkManager != null && benchmarkManager.IsReplaying) step.replay++;
    }

    private string SystemReport()
    {
        var report = new System.Text.StringBuilder("\nMain thread ms mean/peak where available (some contain others)");
        for (int i = 0; i < systems.Length; i++)
            report.Append(" | ").Append(systemNames[i].Label).Append(' ').Append(systems[i].Result(1e6));
        report.Append($" | drawing cameras {(renderFrames > 0 ? renderMs / renderFrames : 0d):0.00}");
        var grown = new List<int>();
        for (int i = 0; i < memory.Length; i++)
            if (memory[i].Grown >= 1048576L) grown.Add(i);
        grown.Sort((a, b) => memory[b].Grown.CompareTo(memory[a].Grown));
        report.Append("\nMemory counters that grew, MiB start>end (some contain others)");
        for (int i = 0; i < Mathf.Min(grown.Count, 10); i++)
            report.Append(" | ").Append(memoryNames[grown[i]]).Append(' ').Append(memory[grown[i]].Growth());
        if (grown.Count == 0) report.Append(" | none");
        report.Append("\nEvery 10 s: ms per frame (player loop, drawing cameras, render thread, GPU), growth of Unity's allocated memory, share of frames in a replay");
        long before = allocatedStart;
        for (int i = 0; i < steps.Length; i++)
        {
            Step step = steps[i];
            if (step.frames == 0) continue;
            report.Append(partTest ? "\n  " + partSteps[Mathf.Min(i, partSteps.Length - 1)].Label + ": " : " | ");
            string graphics = step.timed == 0 ? "n/a, n/a" : $"{step.renderThread / step.timed:0.0}, {step.gpu / step.timed:0.0}";
            report.Append($"{step.ms / step.frames:0.0} ms ({step.game / step.frames:0.0}, {step.cameras / step.frames:0.0}, {graphics}), {(step.allocated - before) / 1048576d:+0;-0;0} MiB, {100f * step.replay / step.frames:0}%");
            before = step.allocated;
        }
        return report.ToString();
    }

    private void ReadMemory()
    {
        textureBytes.Read();
        meshBytes.Read();
        graphicsBytes.Read();
        audioBytes.Read();
        profilerBytes.Read();
        physicsBytes.Read();
        objects.Read();
    }

    private string CounterReport() =>
        $"\nMean/peak where available | draws {draws.Result()} | SetPass {passes.Result()} | materials {materials.Result()} | main thread ms {mainThread.Result(1e6)} | GC allocation KiB {gcBytes.Result(1024)}" +
        DrawSourceReport() +
        $"\nMemory MiB start>end where available | textures {textureBytes.Growth()} | meshes {meshBytes.Growth()} | graphics {graphicsBytes.Growth()} | audio {audioBytes.Growth()} | physics {physicsBytes.Growth()} | profiler {profilerBytes.Growth()} | objects {objects.Growth(1d)}" +
        SystemReport() +
        $"\nTouch mode: {touchFrames.frames} frames, {touchSwitches} switches | controller activity: {controllerFrames.frames} frames" +
        $"\nTouch settings at report time: {GameSettings.TouchAssistNames[GameSettings.TouchAssist]} assist, auto-fire {GameSettings.TouchAutoFire}, gyro {GameSettings.TouchGyro}" +
            $"\nTouch mode frame timing: {touchFrames}\nController-active frame timing: {controllerFrames}" +
        (lookDelay.frames == 0 ? "" : $"\nLook sample to camera pose: {lookDelay.ms / lookDelay.frames:0.00} ms mean, {lookDelay.worst:0.00} ms max (excludes device and display)") +
        (pressDelay.frames == 0 ? "" : $"\nAction latch to Fusion input ({pressDelay.frames} packets): {pressDelay.ms / pressDelay.frames:0.00} ms mean, {pressDelay.worst:0.00} ms max (excludes device, network and display)") +
        $"\nShared warmup {GamePrewarmer.SharedWarmupSeconds:0.00}s | skipped steps this session {GamePrewarmer.WarmupFailures}" +
        (benchmarkManager == null ? "" : $" | map {GamePrewarmer.MapWarmupSeconds:0.00}s, {GamePrewarmer.MapWarmupBatches} batches, {GamePrewarmer.LiveMapSlices} live slices, peak slice {GamePrewarmer.PeakMapSliceMs:0.00} ms") +
        (workloadChanged ? "\nRole, participants or touch mode changed. Excluded from comparison history." : "");
}

// Draws by source, estimated: every 3 s of a benchmark outside replays, the visible renderers of the drones' bodies,
// hands, guns and caps (and their other parts: rims, trails, glows) times the passes they're drawn in: one per
// material, one per shadow cascade if they cast, and the cel shading's ink or coloured lines if their material has
// them. Unity's own draw count that frame, less those, is the map, effects, UI and everything else. isVisible also
// counts a renderer seen only by a shadow, so these lean high. Reads only; cosmetic state is untouched.
public partial class FpsCounter
{
    private const int DrawSourceKinds = 5;
    private static readonly string[] drawSourceNames = { "drone bodies", "hands", "guns", "caps", "other drone parts" };
    private readonly double[] sourceMain = new double[DrawSourceKinds], sourceShadow = new double[DrawSourceKinds], sourceInk = new double[DrawSourceKinds];
    private readonly int[] busiestMain = new int[DrawSourceKinds], busiestShadow = new int[DrawSourceKinds], busiestInk = new int[DrawSourceKinds];
    private readonly int[] frameMain = new int[DrawSourceKinds], frameShadow = new int[DrawSourceKinds], frameInk = new int[DrawSourceKinds];
    private double sourceTotal;
    private int sourceSamples, busiestTotal, busiestDrones;
    private float nextSourceSample;
    private static readonly List<Renderer> sourceScan = new List<Renderer>();
    private static readonly List<Material> sourceMaterials = new List<Material>();
    private static readonly Dictionary<Material, bool> inkMaterials = new Dictionary<Material, bool>();
    private static readonly ShaderTagId LightModeTag = new ShaderTagId("LightMode"), InkTag = new ShaderTagId(ToonInkPass.LightMode);

    private void ResetDrawSources()
    {
        System.Array.Clear(sourceMain, 0, DrawSourceKinds);
        System.Array.Clear(sourceShadow, 0, DrawSourceKinds);
        System.Array.Clear(sourceInk, 0, DrawSourceKinds);
        sourceTotal = 0d;
        sourceSamples = busiestTotal = busiestDrones = 0;
        nextSourceSample = 0f;
    }

    private static bool HasInk(Material material)
    {
        if (inkMaterials.TryGetValue(material, out bool ink)) return ink;
        ink = false;
        Shader shader = material.shader;
        if (shader != null)
            for (int i = 0; i < shader.passCount && !ink; i++)
                ink = shader.FindPassTagValue(i, LightModeTag) == InkTag;
        inkMaterials[material] = ink;
        return ink;
    }

    private static int SourceKind(Renderer r)
    {
        if (r.GetComponentInParent<PlayerCap>(true) != null) return 3;
        if (r.GetComponentInParent<DroneHands>(true) != null) return 1;
        if (r.GetComponentInParent<GunModel>(true) != null || r.GetComponentInParent<GunSatellites>(true) != null) return 2;
        if (r.GetComponentInParent<DroneBody>(true) != null) return 0;
        return 4;
    }

    private void SampleDrawSources(float now)
    {
        if (now < nextSourceSample || draws.Last <= 0) return;
        if (benchmarkManager != null && (benchmarkManager.ShowingReplay || benchmarkManager.ShowingAwards)) return;
        nextSourceSample = now + 3f;
        var asset = UnityEngine.Rendering.Universal.UniversalRenderPipeline.asset;
        int cascades = asset != null && asset.supportsMainLightShadows && asset.shadowDistance > 0f && BrowserGraphics.EffectiveShadows >= 0
            ? Mathf.Max(1, asset.shadowCascadeCount) : 0;
        bool inked = ToonLook.Inked;
        System.Array.Clear(frameMain, 0, DrawSourceKinds);
        System.Array.Clear(frameShadow, 0, DrawSourceKinds);
        System.Array.Clear(frameInk, 0, DrawSourceKinds);
        foreach (Player player in Player.All)
        {
            if (player == null) continue;
            player.GetComponentsInChildren(false, sourceScan);
            foreach (Renderer r in sourceScan)
            {
                if (!r.enabled || r.forceRenderingOff || !r.isVisible) continue;
                r.GetSharedMaterials(sourceMaterials);
                int kind = SourceKind(r);
                bool castsOnly = r.shadowCastingMode == ShadowCastingMode.ShadowsOnly;
                bool casts = cascades > 0 && r.shadowCastingMode != ShadowCastingMode.Off;
                foreach (Material material in sourceMaterials)
                {
                    if (material == null) continue;
                    if (!castsOnly) frameMain[kind]++;
                    if (casts) frameShadow[kind] += cascades;
                    if (inked && !castsOnly && HasInk(material) && material.GetShaderPassEnabled(ToonInkPass.LightMode)
                        && (material.renderQueue > 2500 || (r.renderingLayerMask & ToonInkPass.NearInk) != 0))
                        frameInk[kind]++;
                }
                sourceMaterials.Clear();
            }
            sourceScan.Clear();
        }
        int drones = 0;
        for (int i = 0; i < DrawSourceKinds; i++)
        {
            sourceMain[i] += frameMain[i];
            sourceShadow[i] += frameShadow[i];
            sourceInk[i] += frameInk[i];
            drones += frameMain[i] + frameShadow[i] + frameInk[i];
        }
        sourceTotal += draws.Last;
        sourceSamples++;
        if (draws.Last > busiestTotal)
        {
            busiestTotal = (int)draws.Last;
            busiestDrones = drones;
            System.Array.Copy(frameMain, busiestMain, DrawSourceKinds);
            System.Array.Copy(frameShadow, busiestShadow, DrawSourceKinds);
            System.Array.Copy(frameInk, busiestInk, DrawSourceKinds);
        }
    }

    private string DrawSourceReport()
    {
        if (sourceSamples == 0) return "";
        var text = new System.Text.StringBuilder($"\nDraw sources, estimated ({sourceSamples} samples outside replays, mean: main + shadow + ink):");
        double drones = 0d;
        for (int i = 0; i < DrawSourceKinds; i++)
        {
            double main = sourceMain[i] / sourceSamples, shadow = sourceShadow[i] / sourceSamples, ink = sourceInk[i] / sourceSamples;
            drones += main + shadow + ink;
            text.Append($" {drawSourceNames[i]} {main:0}+{shadow:0}+{ink:0} |");
        }
        text.Append($" rest of the frame (map, effects, UI) {System.Math.Max(0d, sourceTotal / sourceSamples - drones):0} of {sourceTotal / sourceSamples:0}");
        text.Append($"\nBusiest sample, {busiestTotal} draws:");
        for (int i = 0; i < DrawSourceKinds; i++)
            text.Append($" {drawSourceNames[i]} {busiestMain[i]}+{busiestShadow[i]}+{busiestInk[i]} |");
        text.Append($" rest {System.Math.Max(0, busiestTotal - busiestDrones)}");
        return text.ToString();
    }
}
